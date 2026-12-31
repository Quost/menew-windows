# Changelog

## Unreleased

The first steps of Menew for Windows.

- **Command palette** with <kbd>Ctrl</kbd> <kbd>Alt</kbd> <kbd>Space</kbd> or a click on the tray icon: find and open your apps (Start menu and Store apps, the ones you pick first), do math (`12*7.5`, `20% of 340`) and conversions (`5 km to mi`, `100 usd to brl`, the rate fetched on <kbd>Enter</kbd>), see the time in other cities (`tokyo`), set timers and alarms (`timer 10m tea`, with the countdown in the tray tooltip), transform the text you copied (`uppercase`, `base64`...), paste emoji (`emoji rocket`) and search the web. <kbd>Enter</kbd> copies a result (the palette confirms "Copied").
- The palette runs on the same core as Menew for Linux, so both behave and translate the same way.
- **Tray icon** with Open palette, the update items and Quit, usable from the keyboard too (<kbd>Win</kbd> <kbd>B</kbd>, then <kbd>Enter</kbd> or <kbd>Shift</kbd> <kbd>F10</kbd>). Menew runs once: starting it again opens the palette.
- **Automatic updates**, like the Mac app: Menew checks GitHub once a day, downloads new versions in the background and installs them the next time it starts, or right away from the tray menu. Install it with the installer from the GitHub release, or with `winget install Pururucos.Menew` once it is accepted on winget.
- The interface in English, Portuguese, German, Spanish and Chinese (Simplified), following the Windows display language.
- A small diagnostic log on your computer only (`%LocalAppData%\Menew\logs\menew.log`), never sent anywhere.
