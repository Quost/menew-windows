# Menew for Windows: port plan

Status: **planned, no code yet.** This file is the working plan; the website says "planned" until a release exists.

Scope of the first release (what the site promises): command palette, clipboard history, notes. Nothing else.

## What can be reused

The Linux port keeps its logic in `menew-core` (Rust, about 17k lines in 50 files, in `Quost/menew-linux`). Measured on 2026-12-14 by reading the source (a build for Windows was not possible on the machine used, because the bundled SQLite needs a C toolchain for the target):

| Group | Modules | Windows work |
|---|---|---|
| Portable as is | `calculator`, `conversions`, `currency` (needs `curl` swapped), `text_transforms`, `emoji`, `emoji_data`, `quick_links`, `search`, `palette`, `snippets`, `notes`, `markdown`, `i18n`, `strings`, `strings_r1`, `qr`, `sha256`, `timers`, `focus`, `format`, `dev_tools`, `clip_item`, `clip_smart`, `clipboard_view`, `paste_queue`, `recents` | Compile and test on Windows. `recents` and `config` use XDG paths through `dirs`, which already maps to `%APPDATA%`. |
| Needs a platform trait | `clipboard_db` (2 unix-only spots), `private_fs` (0600/0700 permissions, use ACLs), `config`, `setup`, `autostart` (XDG `.desktop`, use the Run registry key), `desktop_entry` (app launcher scan, use Start Menu shortcuts), `script_commands` (5 unix spots, shell scripts), `time_zones` (calls `date` with `TZ`), `ocr` and `capture` (tesseract and the screenshot portal) | Define small traits in core, implement per OS. About 6 files. |
| Linux only, replace | `paste` (uinput, 13 spots), `monitor` (`/proc` and `/sys`, 16 spots), `quick_actions` (16 Linux paths and commands), `sys`, `windows` (snapping through KWin and GNOME), `updates` (`dpkg` and `pkexec`; the feed, semver and Ed25519 checks are portable) | Rewrite for Windows: SendInput, performance counters, Win32 window APIs, MSIX or installer updates. Not in the first release except what the palette needs. |

External commands found in core: `tesseract` (2), `curl` (2), `systemd-inhibit`, `sh`, `pkexec`, `dpkg`, `date`.

## Steps

1. **Extract `menew-core` into its own repository** (or a path dependency) so Linux and Windows consume the same crate. Keep GPL-3.0.
2. **Add a `windows-latest` CI job** that runs `cargo check` and `cargo test` on core. Start informative, make it required once green. (A ready-to-paste job is in the description of Quost/menew-linux PR 32.)
3. **Put the "needs a platform trait" group behind traits**, with the Linux code moved unchanged into the Linux implementation. Core tests must stay green on Linux.
4. **Decide the UI stack** (see below), then build a tray icon, a global hotkey, a clipboard listener and the palette window.
5. **Ship an alpha**: MSIX or an installer signed with Azure Trusted Signing, `winget` manifest, the same signed `update.json` feed as Linux.

## UI stack: decision needed from the maintainer

| Option | For | Against |
|---|---|---|
| Rust core + **WinUI 3 (C#)** UI over FFI | Most native look (Mica, Fluent), accessibility for free | Two toolchains and a bridge (uniffi or csbindgen) |
| Rust core + **Slint** or **egui** | One language, small binary | Not native-looking, weaker screen reader support |
| Rust core + **Tauri 2** (WebView2) | Fast to build rich UI | A web UI in a tray utility, heavier idle memory, against the project's "native" promise |
| Reuse the GTK UI | Least new code | Heavy to ship, looks foreign, poor tray behaviour. Not recommended |

Recommendation: WinUI 3 over a Rust core, because the Mac and Linux apps are native and this keeps the same promise.

## Product notes

- The Windows clipboard history (Win+V) exists, so the clipboard must be clearly better: search, pinned items, snippets, paste as plain text, and secrets never stored.
- Do not take shortcuts PowerToys uses by default (for example Win+Shift+C, Alt+Space for PowerToys Run). Pick a default and detect conflicts.
- Skip window snapping: Windows has it.
- No telemetry, no account, same rules as the other platforms.
