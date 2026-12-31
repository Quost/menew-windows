using Menew.Core;

namespace Menew;

/// <summary>
/// menew-core names its icons like Linux does (freedesktop icon names, "edit-paste-symbolic"); this maps them to
/// Segoe Fluent Icons glyphs, the icons of Windows 11's own UI (Segoe MDL2 Assets on Windows 10 has the same code points).
/// </summary>
internal static class IconGlyphs
{
    private const string Fallback = "\uE7C3"; // Page

    private static readonly Dictionary<string, string> BySymbol = new(StringComparer.Ordinal)
    {
        ["accessories-calculator"] = "\uE8EF", // Calculator
        ["application-x-executable"] = "\uECAA", // AppIconDefault
        ["alarm-symbolic"] = "\uE916", // Stopwatch
        ["preferences-system-time-symbolic"] = "\uE823", // Recent (clock)
        ["x-office-calendar-symbolic"] = "\uE787", // Calendar
        ["web-browser-symbolic"] = "\uE774", // Globe
        ["emblem-symbolic-link"] = "\uE71B", // Link
        ["system-search-symbolic"] = "\uE721", // Search
        ["edit-find-symbolic"] = "\uE721",
        ["edit-paste-symbolic"] = "\uE77F", // Paste
        ["edit-delete-symbolic"] = "\uE74D", // Delete
        ["edit-clear-all-symbolic"] = "\uE894", // Clear
        ["insert-text-symbolic"] = "\uE8D2", // Font
        ["format-text-bold-symbolic"] = "\uE8DD", // Bold
        ["document-new-symbolic"] = "\uE8A5", // Document
        ["list-add-symbolic"] = "\uE710", // Add
        ["view-list-ordered-symbolic"] = "\uE8FD", // BulletedList
        ["view-grid-symbolic"] = "\uE8A9", // ViewAll
        ["view-refresh-symbolic"] = "\uE72C", // Refresh
        ["go-next-symbolic"] = "\uE72A", // Forward
        ["help-about-symbolic"] = "\uE946", // Info
        ["dialog-password-symbolic"] = "\uE8D7", // Permissions
        ["emblem-system-symbolic"] = "\uE713", // Settings
        ["folder-symbolic"] = "\uE8B7", // Folder
        ["utilities-terminal-symbolic"] = "\uE756", // CommandPrompt
        ["utilities-system-monitor-symbolic"] = "\uE9D9", // Diagnostic
        ["system-run-symbolic"] = "\uE945", // LightningBolt
        ["software-update-available-symbolic"] = "\uE895", // Sync
        ["network-wireless-symbolic"] = "\uE701", // Wifi
        ["network-server-symbolic"] = "\uE968", // NetworkTower
        ["video-display-symbolic"] = "\uE7F4", // TVMonitor
        ["display-brightness-symbolic"] = "\uE706", // Brightness
        ["preferences-desktop-screensaver-symbolic"] = "\uE708", // QuietHours
        ["media-playback-start-symbolic"] = "\uE768", // Play
        ["media-playback-pause-symbolic"] = "\uE769", // Pause
        ["media-playback-stop-symbolic"] = "\uE71A", // Stop
        ["applets-screenshooter-symbolic"] = "\uE722", // Camera
        ["application-exit-symbolic"] = "\uE7E8", // PowerButton
    };

    public static string For(PaletteItem item)
    {
        if (item.Icon.IsApp || item.Kind == "app") return BySymbol["application-x-executable"];
        if (item.Icon.Symbol is { } name && BySymbol.TryGetValue(name, out var glyph)) return glyph;
        return item.Kind == "calc" ? BySymbol["accessories-calculator"] : Fallback;
    }
}
