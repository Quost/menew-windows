/*
 * menew_ffi.dll: the C ABI of menew-core for Menew for Windows (the WinUI 3 app calls it with LibraryImport).
 * Written by hand from crates/menew-ffi/src/lib.rs; keep both in step. ABI version 1.
 *
 * Rules
 * - Strings in and out are UTF-8 and NUL-terminated. Every char* returned by a function here is freed with
 *   menew_string_free (never with the CRT or Marshal.FreeHGlobal).
 * - Structured data is JSON. New fields may appear in any object: ignore the ones you do not know.
 * - A NULL return means bad input, an unknown id or an internal error (nothing ever unwinds into the caller).
 * - One engine is used from one thread at a time. menew_fetch_rate blocks on the network: call it off the
 *   UI thread.
 * - Check menew_abi_version() == 1 at startup.
 *
 * Palette item (menew_engine_results returns an array of these):
 *   {"id": "calc", "kind": "calc|action|app|snippet|note|clip|tip|window|profile", "kind_label": "Calculator",
 *    "title": "90", "subtitle": "12*7.5" | null, "icon": {"symbol": "accessories-calculator"} | {"glyph": "🚀"}
 *    | {"app": "<item id>"}, "shortcut": "Ctrl+Alt+V" | null, "keep_open": false}
 *   "symbol" is a freedesktop icon name: map it to a Segoe Fluent Icons glyph. Rows whose action this build
 *   cannot run (clipboard history, notes, capture...) are not returned.
 *
 * Effect (menew_engine_activate returns one; the engine already did Menew's own part):
 *   {"type": "none"}
 *   {"type": "copy", "text": "...", "toast": "Copied: ..."}      put the text on the clipboard, show the toast
 *   {"type": "paste_text", "text": "..."}                        copy, hide the palette, paste into the previous app
 *   {"type": "open_uri", "uri": "https://..."}                   open with the default handler
 *   {"type": "launch_app", "app_id": "..."}                      the id given in menew_engine_set_apps
 *   {"type": "show", "text": "..."}                              show the text in the palette (counts, failures)
 *   {"type": "notify", "text": "...", "detail": "..." | null}    a toast notification
 *   {"type": "fill_query", "text": "..."}                        put the text in the search box
 *   {"type": "fetch_rate", "from": "USD", "to": "BRL"}           menew_fetch_rate on a background thread, then search again
 *   {"type": "refresh"}                                          search again with the same text
 *   {"type": "quit"}
 *   {"type": "command", "id": "..."}                             a feature of a later phase: ignore it if not built yet
 */
#ifndef MENEW_H
#define MENEW_H

#include <stdbool.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct Engine MenewEngine;

uint32_t menew_abi_version(void);

/* lang: "en", "pt", "de", "es", "zh" or a locale such as "pt-BR". recents_path: file of the recent picks
 * (for example %APPDATA%\Menew\recents.json), or NULL to keep them in memory. */
MenewEngine *menew_engine_new(const char *lang, const char *recents_path);
void menew_engine_free(MenewEngine *engine);

/* apps_json: [{"id": "<.lnk path or AppUserModelID>", "name": "Firefox", "keywords": [...], "comment": "..."}].
 * Returns the number of apps, or -1. */
int32_t menew_engine_set_apps(MenewEngine *engine, const char *apps_json);

/* query: the text typed, NULL or "" for the empty search. clipboard_text: the text on the clipboard, or NULL. */
char *menew_engine_results(MenewEngine *engine, const char *query, const char *clipboard_text);

/* item_id: an "id" of the last results. */
char *menew_engine_activate(MenewEngine *engine, const char *item_id);

/* [{"id": 1, "title": "Timer done: tea", "body": "Time's up"}]: call about once a second while timers run. */
char *menew_engine_due_timers(MenewEngine *engine);

/* {"text": "9:58", "tooltip": "tea 9:58"} or null. */
char *menew_engine_tray_text(const MenewEngine *engine);

/* The only network request of the palette, made after Enter on a currency conversion. */
bool menew_fetch_rate(const char *from, const char *to);

void menew_string_free(char *s);

#ifdef __cplusplus
}
#endif

#endif
