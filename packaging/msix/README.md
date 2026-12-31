# Microsoft Store package

The Store signs the package, so Windows installs it without the SmartScreen warning. `scripts/package.ps1` builds
`Menew-<rid>-Store.msix` with every build (CI also installs and starts the x64 one, signed with a throwaway
certificate). Installed from the Store, Menew updates through the Store: its own updater stays off.

## Once, by the maintainer

1. Create a developer account at <https://storedeveloper.microsoft.com> (identity verification; free for
   individuals through this entry point).
2. In Partner Center, reserve the name **Menew**, then open **Product management > Product identity**.
3. Copy `Package/Identity/Name`, `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName` into
   `identity.json` (`name`, `publisher`, `publisherDisplayName`) and set `"reserved": true`.
4. The next release has `Menew-win-x64-Store.msix` and `Menew-win-arm64-Store.msix`: upload both in a submission.

## Submission answers

- Category: Productivity. Price: free.
- Privacy policy URL: <https://github.com/Quost/menew-windows#privacy>
- Website: <https://menew.pururucos.com.br/windows>
- Why `runFullTrust`: "Menew is a desktop (Win32) app: it registers a global shortcut, adds a notification area
  icon, lists and starts the installed apps and pastes text into the app in front."
- Short description (en): "A free, open source command palette in the notification area: apps, math, conversions,
  time zones, timers and text tools."
- Short description (pt-BR): "Uma paleta de comandos grátis e open source na bandeja: apps, contas, conversões,
  fusos, timers e ferramentas de texto."

Version numbers: the Store needs `a.b.c.0` with `a > 0`, so `0.1.0-beta.1` is `1.1.1.0` and `0.1.0` is `1.1.99.0`.
