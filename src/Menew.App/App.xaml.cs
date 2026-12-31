using Menew.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Menew;

/// <summary>
/// Menew runs in the notification area like it runs in the Mac menu bar: no window at start, the
/// palette opens with Ctrl+Alt+Space or a click on the tray icon, Quit is in the tray menu.
/// </summary>
public partial class App : Application
{
    private PaletteWindow? _palette;
    private TrayHost? _tray;
    private Updater? _updater;
    private CoreEngine? _engine;
    private DispatcherQueueTimer? _timerTick;
    private string _tooltip = "";

    public App()
    {
        InitializeComponent();
        // logged on this computer only (Log.cs); the crash itself still happens
        UnhandledException += (_, e) => Log.Write("crash", e.Exception?.ToString() ?? e.Message);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Languages.Current = Languages.Detect();
        _updater = new Updater(text => _tray?.Notify("Menew", text), RemoveTrayIcon, AddTrayIcon);
        if (_updater.ApplyPendingAtStart()) return;
        _engine = StartEngine();
        _palette = new PaletteWindow(_engine, Notify, Quit);
        AddTrayIcon();
        if (_engine is null) Notify("Menew", Strings.L("core_missing"));
        LoadApps();
        StartTimerTick();
        _updater.Start();
    }

    /// <summary>
    /// menew-core (menew_ffi.dll next to Menew.exe). Recent picks live in %AppData%\Menew\recents.json. Null when the
    /// library is missing or from another version: Menew still runs, and the palette says what is wrong.
    /// </summary>
    private static CoreEngine? StartEngine()
    {
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Menew");
            Directory.CreateDirectory(data);
            return new CoreEngine(Languages.Current, Path.Combine(data, "recents.json"));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
            or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log.Error("core", e);
            return null;
        }
    }

    private void Notify(string title, string text) => _tray?.Notify(title, text);

    /// <summary>Once a second: timers that ended become notifications, and the tray tooltip shows the countdown.</summary>
    private void StartTimerTick()
    {
        if (_engine is null) return;
        _timerTick = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timerTick.Interval = TimeSpan.FromSeconds(1);
        _timerTick.IsRepeating = true;
        _timerTick.Tick += (_, _) =>
        {
            if (_engine is null) return;
            foreach (var done in _engine.DueTimers()) Notify(done.Title, done.Body);
            var status = _engine.TrayText();
            var tooltip = status is null ? Strings.L("tray_tooltip") : $"Menew · {status.Tooltip}";
            if (tooltip == _tooltip) return;
            _tooltip = tooltip;
            _tray?.SetTooltip(tooltip);
        };
        _timerTick.Start();
    }

    /// <summary>The tray icon and hotkey; also brings them back when an update install could not start.</summary>
    private void AddTrayIcon()
    {
        if (_tray is not null || _palette is null) return;
        var palette = _palette;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Menew.ico");
        _tray = new TrayHost(icon, palette.Toggle, palette.ShowPalette, Quit, _updater);
        _tooltip = "";
        if (!_tray.HotkeyRegistered)
        {
            _tray.Notify("Menew", Strings.L("hotkey_taken"));
        }
    }

    /// <summary>A second launch of Menew.exe (Program.cs) opens the palette in this one.</summary>
    public void OnRedirected() => _palette?.ShowPalette();

    /// <summary>Scan the installed apps off the UI thread; the palette gets them when ready.</summary>
    private void LoadApps()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        Task.Run(() =>
        {
            var apps = AppIndex.Load();
            queue.TryEnqueue(() =>
            {
                // the engine is used on the UI thread only
                _engine?.SetApps(apps);
                _palette?.AppsChanged();
            });
        });
    }

    private void RemoveTrayIcon()
    {
        _tray?.Dispose();
        _tray = null;
    }

    private void Quit()
    {
        _timerTick?.Stop();
        RemoveTrayIcon();
        _updater?.Dispose();
        _engine?.Dispose();
        _engine = null;
        Exit();
    }
}
