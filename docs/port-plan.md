# Menew for Windows: port plan

Status: **started.** The Rust bridge over the shared core exists (`crates/menew-ffi`); there is no app to download yet, and the website says "planned" until a release exists.

Scope of the first release (what the site promises): command palette, clipboard history, notes. Nothing else.

## Decision: shared Rust core + WinUI 3 (2026-12-27)

- **Logic**: `menew-core` from [Quost/menew-linux](https://github.com/Quost/menew-linux), the same crate Linux runs, with its test vectors (`docs/*-spec.md` there). It builds and passes its tests on Windows; the `core-windows` job of menew-linux keeps it that way, and its `CLAUDE.md` says how platform code is kept apart.
- **Bridge**: `crates/menew-ffi`, a `cdylib` (`menew_ffi.dll`) with a small C ABI that passes JSON (`include/menew.h`). The engine does Menew's own part of an action (search, recents, timers, text transforms, localized texts) and returns an *effect* for what only Windows can do (copy, paste, open, launch, notify).
- **Interface**: WinUI 3 in C#, calling the DLL with `LibraryImport`. The shell of the draft PR #1 (`TrayHost`, `AppIndex`, the hotkey, the Velopack/winget release pipeline) is reused; its C# core (`Calculator.cs`, `Palette.cs`, `Search.cs`...) is replaced by the DLL.
- Why not the alternatives: a C# core would be a third copy of the logic to keep at parity with the Mac; Slint/egui and Tauri give up the native look and screen reader support the Mac and Linux apps have.

## Steps

1. ✅ `menew-core` builds and tests on Windows (menew-linux: `private_fs`, time zones through chrono-tz, the script launcher, the update feed without the Linux install steps; `scripts/check-core-windows.sh`, CI job `core-windows`).
2. ✅ `menew-ffi`: engine, palette results, activation with effects, timers, tray countdown, currency fetch; tests on Linux, type-checked for Windows; CI job `Core` builds the DLL on Windows and checks every function of `menew.h` is exported.
3. ⬜ Lock file: once step 1 is merged in menew-linux, run `cargo generate-lockfile` here and commit `Cargo.lock` (until then build with the `--config 'patch...'` line in `crates/menew-ffi/Cargo.toml`).
4. ⬜ C# side on top of PR #1: `NativeCore.cs` (`LibraryImport` + the JSON records), the palette window driven by `menew_engine_results` / `menew_engine_activate`, the effects (clipboard, `SendInput` paste, `ShellExecute`, toasts), the Start menu scan passed with `menew_engine_set_apps`, the DLL copied next to the app in `package.ps1`. Needs a Windows machine with the .NET SDK and Visual Studio's WinUI workload.
5. ⬜ Clipboard history: a Windows listener (`AddClipboardFormatListener`) feeding `clipboard_db` through new FFI calls; skip `ExcludeClipboardContentFromMonitorProcessing` and `CanIncludeInClipboardHistory=0` formats (the Windows way of marking passwords).
6. ⬜ Notes: `notes.rs` through the FFI; protected notes in the Windows Credential Manager with Windows Hello.
7. ⬜ Alpha: signed installer (Azure Trusted Signing), winget, the same signed `update.json` feed as Linux (the feed code in `updates.rs` already builds on Windows).

## Product notes

- The Windows clipboard history (Win+V) exists, so the clipboard must be clearly better: search, pinned items, snippets, paste as plain text, and secrets never stored.
- Do not take shortcuts PowerToys uses by default (for example Win+Shift+C, Alt+Space for PowerToys Run). The default is Ctrl+Alt+Space, like Linux; detect conflicts.
- Skip window snapping: Windows has it.
- No telemetry, no account, same rules as the other platforms.
