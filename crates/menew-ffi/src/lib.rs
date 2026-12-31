//! C ABI over `menew-core` for the WinUI 3 app (C# `LibraryImport`), so Windows runs the same palette
//! engine, rules and test vectors as Menew for Linux.
//!
//! Conventions (also in `include/menew.h`):
//! - Strings in and out are UTF-8 and NUL-terminated. Every string this library returns is released
//!   with `menew_string_free`, never with the C# or C allocator.
//! - Structured data crosses as JSON (apps in, palette items and effects out), so the C# side needs no
//!   struct layouts and the ABI stays the same when a field is added.
//! - Nothing unwinds across the boundary: a panic or bad input returns NULL (or `false`).
//! - An engine is used from one thread at a time (the UI thread). `menew_fetch_rate` is the only call
//!   that blocks (one HTTPS request) and does not take an engine, so it runs on a background thread.
//!
//! The split with the app: the engine does everything that is Menew's own logic (search and ranking,
//! recents, timers, text transforms, localized texts); `menew_engine_activate` hands back an *effect*,
//! the part only the operating system can do (copy, open a link, start an app, paste, notify).

use menew_core::desktop_entry::DesktopApp;
use menew_core::i18n::Language;
use menew_core::palette::{self, ClipContext, ClipHit, Icon, ItemAction, Kind, PaletteContext, PaletteItem};
use menew_core::quick_links::{self, QuickLink};
use menew_core::recents::Recents;
use menew_core::strings::tr;
use menew_core::time_zones::{TzCtx, Zone};
use menew_core::timers::{self, TimerStore};
use menew_core::{currency, dev_tools};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::ffi::{c_char, CStr, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::PathBuf;

/// Version of this ABI. Bumped when a function changes meaning or a JSON field is removed or renamed
/// (adding fields or functions keeps it). The app refuses to start with a DLL of another version.
pub const ABI_VERSION: u32 = 1;

/// The palette engine and the state it keeps between searches.
pub struct Engine {
    lang: Language,
    apps: Vec<DesktopApp>,
    recents: Recents,
    recents_path: Option<PathBuf>,
    links: Vec<QuickLink>,
    world_clocks: Vec<Zone>,
    timers: TimerStore,
    /// The items of the last search, so an activation names an item by its id.
    last: Vec<PaletteItem>,
}

impl Engine {
    pub fn new(lang: Language, recents_path: Option<PathBuf>) -> Self {
        let recents = recents_path.as_deref().map(Recents::load_from).unwrap_or_default();
        Self {
            lang,
            apps: Vec::new(),
            recents,
            recents_path,
            links: quick_links::defaults(),
            world_clocks: Vec::new(),
            timers: TimerStore::default(),
            last: Vec::new(),
        }
    }

    /// Replace the app list (the app scans the Start menu and the packaged apps, in C#).
    pub fn set_apps(&mut self, json: &str) -> Result<usize, serde_json::Error> {
        let apps: Vec<AppIn> = serde_json::from_str(json)?;
        self.apps = apps.into_iter().map(AppIn::into_desktop_app).collect();
        Ok(self.apps.len())
    }

    /// Items for the text typed (or the empty search), as the JSON array the palette window shows.
    pub fn results(&mut self, query: &str, clipboard_text: Option<String>) -> String {
        let clip = ClipContext::default();
        let ctx = PaletteContext {
            lang: self.lang,
            apps: &self.apps,
            recents: &self.recents,
            clipboard_text,
            tz: TzCtx::system(),
            links: &self.links,
            world_clocks: &self.world_clocks,
            timers: &self.timers,
            focus_running: false,
            scripts: &[],
            autostart_on: false,
            clip,
            notes: &[],
            extra: &[],
        };
        // the clipboard history comes in a later phase: no history entries yet
        let no_history = |_: &str| -> Vec<ClipHit> { Vec::new() };
        // rows whose action this build cannot run yet (clipboard history, notes, capture...) stay out
        self.last = palette::results(&ctx, query, &no_history).into_iter().filter(|i| runs_here(&i.action)).collect();
        let out: Vec<ItemOut> = self.last.iter().map(|i| ItemOut::from_item(i, self.lang)).collect();
        serde_json::to_string(&out).unwrap_or_else(|_| "[]".into())
    }

    /// Run the item with this id from the last search: Menew's own part here, the system's part returned
    /// as an effect. `None` when the id is not in the last search.
    pub fn activate(&mut self, id: &str, now: f64) -> Option<Value> {
        let item = self.last.iter().find(|i| i.id == id)?.clone();
        if item.remember {
            self.recents.remember(&item.id);
            if let Some(p) = &self.recents_path {
                let _ = self.recents.save_to(p);
            }
        }
        Some(self.effect(&item.action, now))
    }

    fn effect(&mut self, action: &ItemAction, now: f64) -> Value {
        let lang = self.lang;
        let copy = |text: &str| json!({"type": "copy", "text": text, "toast": tr("copied_value", lang, &[text])});
        match action {
            ItemAction::None => json!({"type": "none"}),
            ItemAction::Copy(t) => copy(t),
            ItemAction::OpenUri(u) => json!({"type": "open_uri", "uri": u}),
            ItemAction::LaunchApp(id) => json!({"type": "launch_app", "app_id": id}),
            ItemAction::PasteText(t) => json!({"type": "paste_text", "text": t}),
            ItemAction::TransformCopy { transform, text } => match transform.apply(text, lang) {
                Some(r) if transform.is_info() => json!({"type": "show", "text": r}),
                Some(r) => json!({"type": "copy", "text": r, "toast": tr("tt_done", lang, &[])}),
                None => json!({"type": "show", "text": transform.failure(lang)}),
            },
            ItemAction::FetchRate { from, to, .. } => json!({"type": "fetch_rate", "from": from, "to": to}),
            ItemAction::StartTimer { label, secs } => {
                let end = now + secs;
                self.timers.add(label, end, false);
                let when = timers::clock(end, &TzCtx::system(), lang);
                notify(tr("toast_timer_set", lang, &[&when]), label)
            }
            ItemAction::StartAlarm { label, end } => {
                self.timers.add(label, *end, true);
                let when = timers::clock(*end, &TzCtx::system(), lang);
                notify(tr("toast_alarm_set", lang, &[&when]), label)
            }
            ItemAction::CancelTimer(id) => {
                self.timers.cancel(*id);
                json!({"type": "refresh"})
            }
            ItemAction::FillQuery(q) => json!({"type": "fill_query", "text": q}),
            ItemAction::GenerateUuid => copy(&dev_tools::uuid_v4()),
            ItemAction::CopyUnixTimestamp => copy(&dev_tools::now_secs().to_string()),
            ItemAction::Quit => json!({"type": "quit"}),
            // the features of later phases (clipboard, notes, capture, focus...): the app runs what it has
            other => json!({"type": "command", "id": other.describe()}),
        }
    }

    /// Timers and alarms that ended by `now`, as notifications (title and body like Linux), removed from
    /// the list. The app calls it about once a second while any timer runs.
    pub fn due_timers(&mut self, now: f64) -> String {
        let lang = self.lang;
        let tz = TzCtx::system();
        let out: Vec<Value> = self
            .timers
            .take_due(now)
            .into_iter()
            .map(|c| {
                let title = tr(if c.is_alarm { "alarm" } else { "timer_done" }, lang, &[]);
                let title = if c.label.is_empty() { title } else { format!("{title}: {}", c.label) };
                let body = if c.is_alarm { timers::clock(c.end, &tz, lang) } else { tr("time_up", lang, &[]) };
                json!({"id": c.id, "title": title, "body": body})
            })
            .collect();
        Value::Array(out).to_string()
    }

    /// The countdown for the tray tooltip, `null` when no timer runs.
    pub fn tray_text(&self, now: f64) -> Value {
        let off = TzCtx::system().offset(&Zone::Local, now as i64).unwrap_or(0);
        match self.timers.segment(now, self.lang, off) {
            Some((text, tooltip)) => json!({"text": text, "tooltip": tooltip}),
            None => Value::Null,
        }
    }
}

/// Whether [`Engine::effect`] turns this action into something the Windows app does today; the others
/// come back as `command` and their rows are left out of the results until the app builds them.
fn runs_here(action: &ItemAction) -> bool {
    matches!(
        action,
        ItemAction::None
            | ItemAction::Copy(_)
            | ItemAction::OpenUri(_)
            | ItemAction::LaunchApp(_)
            | ItemAction::PasteText(_)
            | ItemAction::TransformCopy { .. }
            | ItemAction::FetchRate { .. }
            | ItemAction::StartTimer { .. }
            | ItemAction::StartAlarm { .. }
            | ItemAction::CancelTimer(_)
            | ItemAction::FillQuery(_)
            | ItemAction::GenerateUuid
            | ItemAction::CopyUnixTimestamp
            | ItemAction::Quit
    )
}

fn notify(text: String, detail: &str) -> Value {
    json!({"type": "notify", "text": text, "detail": (!detail.is_empty()).then_some(detail)})
}

/// An app found by the Windows app: a Start menu shortcut or a packaged app.
#[derive(Deserialize)]
struct AppIn {
    /// What `launch_app` gives back: the shortcut path or the AppUserModelID.
    id: String,
    name: String,
    #[serde(default)]
    keywords: Vec<String>,
    #[serde(default)]
    comment: Option<String>,
}

impl AppIn {
    fn into_desktop_app(self) -> DesktopApp {
        DesktopApp {
            file_path: PathBuf::from(&self.id),
            id: self.id,
            name: self.name,
            generic_name: None,
            comment: self.comment,
            exec: String::new(),
            icon: None,
            categories: Vec::new(),
            keywords: self.keywords,
            terminal: false,
        }
    }
}

#[derive(Serialize)]
struct ItemOut {
    id: String,
    kind: &'static str,
    kind_label: String,
    title: String,
    subtitle: Option<String>,
    icon: Value,
    shortcut: Option<String>,
    keep_open: bool,
}

impl ItemOut {
    fn from_item(i: &PaletteItem, lang: Language) -> Self {
        Self {
            id: i.id.clone(),
            kind: kind_id(i.kind),
            kind_label: i.kind.label(lang),
            title: i.title.clone(),
            subtitle: i.subtitle.clone(),
            icon: match &i.icon {
                // freedesktop names: the app maps them to Segoe Fluent Icons
                Icon::Symbol(name) => json!({"symbol": name}),
                Icon::Glyph(text) => json!({"glyph": text}),
                // the app draws the icon of the app with this id
                Icon::App(_) => json!({"app": i.id}),
            },
            shortcut: i.shortcut.clone(),
            keep_open: i.keep_open,
        }
    }
}

fn kind_id(k: Kind) -> &'static str {
    match k {
        Kind::Calc => "calc",
        Kind::Action => "action",
        Kind::Profile => "profile",
        Kind::Window => "window",
        Kind::App => "app",
        Kind::Snippet => "snippet",
        Kind::Note => "note",
        Kind::Clip => "clip",
        Kind::Tip => "tip",
    }
}

// ---- the C ABI ----

/// # Safety
/// `p` is NULL or a NUL-terminated string valid for the call.
unsafe fn arg<'a>(p: *const c_char) -> Option<&'a str> {
    if p.is_null() {
        return None;
    }
    CStr::from_ptr(p).to_str().ok()
}

fn out(s: String) -> *mut c_char {
    CString::new(s).map(CString::into_raw).unwrap_or(std::ptr::null_mut())
}

fn guard<T>(fallback: T, f: impl FnOnce() -> T) -> T {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(fallback)
}

fn now_secs() -> f64 {
    std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map(|d| d.as_secs_f64()).unwrap_or(0.0)
}

#[no_mangle]
pub extern "C" fn menew_abi_version() -> u32 {
    ABI_VERSION
}

/// A new engine. `lang`: "en", "pt", "de", "es", "zh" (a locale like "pt-BR" works too). `recents_path`:
/// the file of the recent picks, or NULL to keep them in memory only. Free with `menew_engine_free`.
///
/// # Safety
/// The arguments are NULL or NUL-terminated strings.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_new(lang: *const c_char, recents_path: *const c_char) -> *mut Engine {
    guard(std::ptr::null_mut(), || {
        let lang = arg(lang).map(Language::from_code).unwrap_or(Language::En);
        let recents = arg(recents_path).filter(|p| !p.is_empty()).map(PathBuf::from);
        Box::into_raw(Box::new(Engine::new(lang, recents)))
    })
}

/// # Safety
/// `engine` is NULL or a pointer from `menew_engine_new` not freed yet.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_free(engine: *mut Engine) {
    if !engine.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(engine))));
    }
}

/// Replace the apps: a JSON array of `{"id", "name", "keywords"?, "comment"?}`. Returns how many, or -1.
///
/// # Safety
/// `engine` comes from `menew_engine_new`; `apps_json` is a NUL-terminated string.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_set_apps(engine: *mut Engine, apps_json: *const c_char) -> i32 {
    guard(-1, || {
        let (Some(e), Some(json)) = (engine.as_mut(), arg(apps_json)) else { return -1 };
        e.set_apps(json).map(|n| n as i32).unwrap_or(-1)
    })
}

/// The palette items for `query` (NULL or "" is the empty search), as a JSON array. `clipboard_text` is the
/// text on the clipboard now, or NULL.
///
/// # Safety
/// `engine` comes from `menew_engine_new`; the strings are NULL or NUL-terminated.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_results(engine: *mut Engine, query: *const c_char, clipboard_text: *const c_char) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        let Some(e) = engine.as_mut() else { return std::ptr::null_mut() };
        let clip = arg(clipboard_text).filter(|t| !t.is_empty()).map(str::to_string);
        out(e.results(arg(query).unwrap_or(""), clip))
    })
}

/// Run the item `item_id` of the last results. Returns the effect as JSON (`{"type": "copy", ...}`,
/// see `include/menew.h`), or NULL when the id is unknown.
///
/// # Safety
/// `engine` comes from `menew_engine_new`; `item_id` is a NUL-terminated string.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_activate(engine: *mut Engine, item_id: *const c_char) -> *mut c_char {
    guard(std::ptr::null_mut(), || {
        let (Some(e), Some(id)) = (engine.as_mut(), arg(item_id)) else { return std::ptr::null_mut() };
        e.activate(id, now_secs()).map(|v| out(v.to_string())).unwrap_or(std::ptr::null_mut())
    })
}

/// Timers and alarms that just ended, as a JSON array of `{"id", "title", "body"}` notifications.
///
/// # Safety
/// `engine` comes from `menew_engine_new`.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_due_timers(engine: *mut Engine) -> *mut c_char {
    guard(std::ptr::null_mut(), || match engine.as_mut() {
        Some(e) => out(e.due_timers(now_secs())),
        None => std::ptr::null_mut(),
    })
}

/// The countdown for the tray, `{"text", "tooltip"}`, or `null` when no timer runs.
///
/// # Safety
/// `engine` comes from `menew_engine_new`.
#[no_mangle]
pub unsafe extern "C" fn menew_engine_tray_text(engine: *const Engine) -> *mut c_char {
    guard(std::ptr::null_mut(), || match engine.as_ref() {
        Some(e) => out(e.tray_text(now_secs()).to_string()),
        None => std::ptr::null_mut(),
    })
}

/// Fetch the exchange rate for a `fetch_rate` effect (the one network request of the palette, made only
/// when the user pressed Enter). Blocks: call it off the UI thread, then search again to show the value.
///
/// # Safety
/// The arguments are NUL-terminated strings.
#[no_mangle]
pub unsafe extern "C" fn menew_fetch_rate(from: *const c_char, to: *const c_char) -> bool {
    guard(false, || match (arg(from), arg(to)) {
        (Some(f), Some(t)) => currency::fetch_rate(f, t).is_some(),
        _ => false,
    })
}

/// Release a string returned by this library.
///
/// # Safety
/// `s` is NULL or a string from this library not freed yet.
#[no_mangle]
pub unsafe extern "C" fn menew_string_free(s: *mut c_char) {
    if !s.is_null() {
        drop(CString::from_raw(s));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn engine() -> Engine {
        let mut e = Engine::new(Language::En, None);
        e.set_apps(r#"[{"id":"C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Firefox.lnk","name":"Firefox"},
                       {"id":"Microsoft.WindowsCalculator_8wekyb3d8bbwe!App","name":"Calculator","keywords":["calc"]}]"#)
            .unwrap();
        e
    }

    fn items(e: &mut Engine, q: &str) -> Vec<Value> {
        serde_json::from_str::<Vec<Value>>(&e.results(q, None)).unwrap()
    }

    #[test]
    fn math_is_the_first_result_and_copies_the_value() {
        let mut e = engine();
        let list = items(&mut e, "12*7.5");
        assert_eq!(list[0]["kind"], "calc");
        assert_eq!(list[0]["title"], "90");
        let fx = e.activate(list[0]["id"].as_str().unwrap(), 0.0).unwrap();
        assert_eq!(fx["type"], "copy");
        assert_eq!(fx["text"], "90");
    }

    #[test]
    fn apps_are_found_and_launched_by_their_windows_id() {
        let mut e = engine();
        let list = items(&mut e, "firef");
        let app = list.iter().find(|i| i["kind"] == "app").expect("an app row");
        assert_eq!(app["title"], "Firefox");
        let fx = e.activate(app["id"].as_str().unwrap(), 0.0).unwrap();
        assert_eq!(fx["type"], "launch_app");
        assert!(fx["app_id"].as_str().unwrap().ends_with("Firefox.lnk"));
        // picked: it comes first in the empty search
        assert_eq!(e.recents.list.first().map(String::as_str), app["id"].as_str());
    }

    #[test]
    fn conversions_and_currency_ask_the_app_to_fetch() {
        let mut e = engine();
        let list = items(&mut e, "5 km to mi");
        assert_eq!(list[0]["kind"], "calc");
        assert!(list[0]["title"].as_str().unwrap().starts_with("3.1"), "{}", list[0]["title"]);
        let list = items(&mut e, "100 usd to brl");
        let fx = e.activate(list[0]["id"].as_str().unwrap(), 0.0).unwrap();
        assert_eq!(fx, json!({"type": "fetch_rate", "from": "USD", "to": "BRL"}));
    }

    #[test]
    fn a_timer_notifies_then_ends() {
        let mut e = engine();
        let list = items(&mut e, "timer 10m tea");
        let id = list.iter().find(|i| i["id"].as_str().unwrap().starts_with("timer")).expect("timer row")["id"].clone();
        let fx = e.activate(id.as_str().unwrap(), 1000.0).unwrap();
        assert_eq!(fx["type"], "notify");
        assert_eq!(fx["detail"], "tea");
        assert_eq!(e.due_timers(1000.0 + 599.0), "[]");
        let due: Vec<Value> = serde_json::from_str(&e.due_timers(1000.0 + 600.0)).unwrap();
        assert_eq!(due.len(), 1);
        assert_eq!(due[0]["title"], "Timer done: tea");
    }

    #[test]
    fn pasted_or_deeply_nested_input_does_not_crash() {
        // the palette runs on the UI thread, whose stack is 1 MB on Windows
        std::thread::Builder::new()
            .stack_size(1 << 20)
            .spawn(|| {
                let mut e = engine();
                for q in ["(".repeat(100_000), format!("{}1", "-".repeat(100_000)), format!("{}1", "√".repeat(300)), "1^".repeat(250) + "1", "[".repeat(10_000), "{".repeat(10_000)] {
                    let _ = items(&mut e, &q);
                }
            })
            .unwrap()
            .join()
            .unwrap();
    }

    #[test]
    fn no_row_needs_a_feature_this_build_lacks() {
        let mut e = engine();
        let queries = ["", "a", "c", "s", "clip", "note", "lock", "snap", "focus", "shot", "emoji", "uuid", "quit", "upper hello", "time tokyo", "100 usd to eur"];
        for q in queries {
            for item in items(&mut e, q) {
                let fx = e.activate(item["id"].as_str().unwrap(), 0.0).unwrap();
                assert_ne!(fx["type"], "command", "{q:?}: {item}");
            }
        }
    }

    #[test]
    fn the_abi_round_trips_and_survives_bad_input() {
        unsafe {
            let lang = CString::new("pt-BR").unwrap();
            let e = menew_engine_new(lang.as_ptr(), std::ptr::null());
            assert!(!e.is_null());
            let q = CString::new("2+2").unwrap();
            let r = menew_engine_results(e, q.as_ptr(), std::ptr::null());
            let list: Vec<Value> = serde_json::from_str(CStr::from_ptr(r).to_str().unwrap()).unwrap();
            menew_string_free(r);
            assert_eq!(list[0]["title"], "4");
            let id = CString::new(list[0]["id"].as_str().unwrap()).unwrap();
            let fx = menew_engine_activate(e, id.as_ptr());
            assert!(CStr::from_ptr(fx).to_str().unwrap().contains("Copiado"));
            menew_string_free(fx);
            let unknown = CString::new("no-such-item").unwrap();
            assert!(menew_engine_activate(e, unknown.as_ptr()).is_null());
            let bad = CString::new("{not json").unwrap();
            assert_eq!(menew_engine_set_apps(e, bad.as_ptr()), -1);
            assert_eq!(menew_engine_set_apps(std::ptr::null_mut(), bad.as_ptr()), -1);
            assert!(menew_engine_results(std::ptr::null_mut(), q.as_ptr(), std::ptr::null()).is_null());
            menew_engine_free(e);
            menew_engine_free(std::ptr::null_mut());
            menew_string_free(std::ptr::null_mut());
        }
        assert_eq!(menew_abi_version(), ABI_VERSION);
    }
}
