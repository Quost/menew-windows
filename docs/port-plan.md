# Menew for Windows: port plan

Status: **started.** The Rust bridge over the shared core exists (`crates/menew-ffi`); there is no app to download yet, and the website says "planned" until a release exists.

Scope of the first release (what the site promises): command palette, clipboard history, notes. Nothing else.

## Decision: shared Rust core + WinUI 3 (2026-12-27)

- **Logic**: `menew-core` from [Quost/menew-linux](https://github.com/Quost/menew-linux), the same crate Linux runs, with its test vectors (`docs/*-spec.md` there). It builds and passes its tests on Windows; the `core-windows` job of menew-linux keeps it that way, and its `CLAUDE.md` says how platform code is kept apart.
- **Bridge**: `crates/menew-ffi`, a `cdylib` (`menew_ffi.dll`) with a small C ABI that passes JSON (`include/menew.h`). The engine does Menew's own part of an action (search, recents, timers, text transforms, localized texts) and returns an *effect* for what only Windows can do (copy, paste, open, launch, notify).
- **Interface**: WinUI 3 in C#, calling the DLL with `LibraryImport`. The shell of the draft PR #1 (`TrayHost`, `AppIndex`, the hotkey, the Velopack/winget release pipeline) is reused; its C# core (`Calculator.cs`, `Palette.cs`, `Search.cs`...) is replaced by the DLL.
- Why not the alternatives: a C# core would be a third copy of the logic to keep at parity with the Mac; Slint/egui and Tauri give up the native look and screen reader support the Mac and Linux apps have.

## Steps

1. ✅ `menew-core` builds and tests on Windows (Quost/menew-linux#41: `private_fs`, time zones through chrono-tz, the script launcher, the update feed without the Linux install steps, no console window for helper programs, a depth limit in the calculator; `scripts/check-core-windows.sh`).
2. ✅ `crates/menew-ffi`: engine, palette results, activation with effects, timers, tray countdown, currency fetch; rows whose action Windows cannot run yet are left out. menew-core is pinned by commit, `Cargo.lock` committed.
3. ✅ Build: `build/MenewFfi.targets` runs cargo from the .NET build (the app's RuntimeIdentifier, x64 and ARM64; the tests' own machine), the CRT linked statically, the DLL next to `Menew.exe` and in the Velopack package. The existing CI builds and tests it on Windows with no workflow change: `dotnet test` runs the engine tests through the real DLL.
4. ✅ C# side: `CoreEngine.cs` (`LibraryImport` + JSON), the palette window driven by the engine, the effects (clipboard, paste into the previous app with `SendInput`, `ShellExecute`, tray notifications, the currency request off the UI thread), the Start menu scan passed with `SetApps`, timers in the tray tooltip. Needs a run on a real Windows desktop.
5. ⬜ Clipboard history: a Windows listener (`AddClipboardFormatListener`) feeding `clipboard_db` through new FFI calls; skip `ExcludeClipboardContentFromMonitorProcessing` and `CanIncludeInClipboardHistory=0` formats (the Windows way of marking passwords).
6. ⬜ Notes: `notes.rs` through the FFI; protected notes in the Windows Credential Manager with Windows Hello.
7. 🟡 Releases: Velopack installer and updates are in place (`release.yml`); first preview `0.1.0-beta.1`. Microsoft Store package built and install-tested in CI (`packaging/msix`); waiting for the name reservation. Still to do: signing of the direct download (SignPath Foundation; Azure Artifact Signing is not offered to individuals in Brazil) and winget for a stable version.

## Product notes

- The Windows clipboard history (Win+V) exists, so the clipboard must be clearly better: search, pinned items, snippets, paste as plain text, and secrets never stored.
- Do not take shortcuts PowerToys uses by default (for example Win+Shift+C, Alt+Space for PowerToys Run). The default is Ctrl+Alt+Space, like Linux; detect conflicts.
- Skip window snapping: Windows has it.
- No telemetry, no account, same rules as the other platforms.
