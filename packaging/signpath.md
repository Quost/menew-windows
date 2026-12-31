# Signing the direct download (SignPath Foundation)

Free code signing for open source projects, to apply for at <https://signpath.org>. Not requested yet. Read their
current terms there first: the notes below come from secondary summaries.

## Before applying

- Turn on multi-factor authentication on the GitHub account.
- A release must exist (0.1.0-beta.1 does) and be built by CI (`.github/workflows/release.yml`).
- Every component must be open source. To ask them: the self-contained build ships Microsoft's Windows App SDK and
  .NET runtime files; .NET is MIT, the Windows App SDK binaries have a Microsoft license.

## Answers for the application

- Project: Menew for Windows, <https://github.com/Quost/menew-windows>, GPL-3.0-only (name and icon: `TRADEMARK.md`).
- Website: <https://menew.pururucos.com.br/windows>
- Description: a free command palette in the notification area: apps, math, conversions, time zones, timers, text tools.
- Privacy: <https://github.com/Quost/menew-windows#privacy> (no telemetry).
- Team: the maintainer (@Quost) is author, reviewer and approver.
- Artifacts to sign: `Menew.exe`, `menew_ffi.dll`, the Velopack `Update.exe` and `Setup.exe` (x64 and ARM64).

## After approval

Add the code signing policy and SignPath's credit to the README in the wording their terms ask for, and the signing
request step to `release.yml`.
