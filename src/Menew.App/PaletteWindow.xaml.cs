using System.Diagnostics;
using Menew.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;

namespace Menew;

/// <summary>One row of the list (x:Bind needs a type of this assembly).</summary>
public sealed partial class PaletteRow(PaletteItem item)
{
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Emoji = new("Segoe UI Emoji");

    public PaletteItem Item { get; } = item;
    public string Title => Item.Title;
    public string Subtitle => Item.Subtitle ?? "";
    public Visibility SubtitleVisibility => string.IsNullOrEmpty(Item.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    public string KindLabel => Item.KindLabel;
    public string IconText => Item.Icon.Glyph ?? IconGlyphs.For(Item);
    public FontFamily IconFont => Item.Icon.Glyph is null ? Symbols : Emoji;

    // the name screen readers announce for the row (UIA falls back to ToString for data items)
    public override string ToString() => string.IsNullOrEmpty(Item.Subtitle) ? Title : $"{Title}, {Subtitle}";
}

/// <summary>
/// The command palette (the Mac's <c>Palette.swift</c> window): a floating, borderless, always on
/// top window with acrylic, centered on the display under the mouse, hidden when it loses focus. The rows and what
/// Enter does come from menew-core (<see cref="CoreEngine"/>); this window does the Windows part of each effect.
/// </summary>
public sealed partial class PaletteWindow : Window
{
    private const int WidthDip = 680, HeightDip = 440;
    // how long "Copied: 42" stays in the footer before the palette goes away
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromMilliseconds(700);

    // how long Windows needs to give the focus back to the previous app before Ctrl+V reaches it
    private static readonly TimeSpan PasteDelay = TimeSpan.FromMilliseconds(120);

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _hideTimer;
    private readonly CoreEngine? _engine;
    private readonly Action<string, string> _notify;
    private readonly Action _quit;
    private string? _clipboardText;
    private nint _previousWindow;
    private int _fetches;

    /// <param name="engine">menew-core, or null when menew_ffi.dll could not be loaded (the palette then says so).</param>
    /// <param name="notify">A notification (title, text) from the tray icon.</param>
    public PaletteWindow(CoreEngine? engine, Action<string, string> notify, Action quit)
    {
        _engine = engine;
        _notify = notify;
        _quit = quit;
        InitializeComponent();
        Query.PlaceholderText = Strings.L("search_placeholder");
        AutomationProperties.SetName(Query, Strings.L("search_placeholder"));
        ExtendsContentIntoTitleBar = true;
        _hideTimer = DispatcherQueue.CreateTimer();
        _hideTimer.Interval = CopiedFeedback;
        _hideTimer.IsRepeating = false;
        _hideTimer.Tick += (_, _) => Hide();

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Menew.ico"));

        // Alt+F4 or the system closing it only hides the palette; Quit is in the tray
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
        };
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) Hide();
        };
    }

    /// <summary>The engine got a new app list: search again if the palette is open.</summary>
    public void AppsChanged()
    {
        if (AppWindow.IsVisible) Refresh();
    }

    public void Toggle()
    {
        if (AppWindow.IsVisible) Hide();
        else ShowPalette();
    }

    public void ShowPalette()
    {
        _hideTimer.Stop();
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var front = Native.GetForegroundWindow();
        if (front != hwnd) _previousWindow = front;
        PlaceOnActiveDisplay();
        Query.Text = "";
        _clipboardText = null;
        Refresh();
        _ = ReadClipboardAsync();
        AppWindow.Show(true);
        Activate();
        Native.SetForegroundWindow(hwnd);
        Query.Focus(FocusState.Programmatic);
    }

    /// <summary>The text on the clipboard feeds the text tools ("uppercase", "base64"...): read it once per opening.</summary>
    private async Task ReadClipboardAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text)) return;
            var text = await content.GetTextAsync();
            if (!AppWindow.IsVisible) return;
            _clipboardText = text;
            if (Query.Text.Trim().Length > 0) Refresh();
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            // another app holds the clipboard: the text tools just have nothing to work on
        }
    }

    public void Hide()
    {
        _hideTimer.Stop();
        AppWindow.Hide();
    }

    /// <summary>Centered horizontally, a quarter down, on the display with the mouse (like the Mac).</summary>
    private void PlaceOnActiveDisplay()
    {
        Native.GetCursorPos(out var pt);
        var area = DisplayArea.GetFromPoint(new PointInt32(pt.X, pt.Y), DisplayAreaFallback.Primary).WorkArea;
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var w = (int)(WidthDip * scale);
        var h = (int)(HeightDip * scale);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + area.Height / 4, w, h));
    }

    private void Refresh()
    {
        if (_engine is null)
        {
            Results.ItemsSource = null;
            SetFooter(Strings.L("core_missing"));
            return;
        }
        var items = _engine.Results(Query.Text, _clipboardText);
        Results.ItemsSource = items.Select(i => new PaletteRow(i)).ToList();
        if (items.Count > 0) Results.SelectedIndex = 0;
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        var row = Results.SelectedItem as PaletteRow;
        var text = row is null
            ? (Query.Text.Trim().Length > 0 ? Strings.L("nothing_found", Query.Text.Trim()) : "")
            : Strings.L(row.Item.Kind switch
            {
                "calc" => "hint_copy",
                "app" => "hint_open",
                _ => "hint_run",
            });
        SetFooter(text);
    }

    private void SetFooter(string text)
    {
        if (Footer.Text == text) return;
        Footer.Text = text;
        // the footer is a polite live region (PaletteWindow.xaml): tell screen readers it changed
        FrameworkElementAutomationPeer.FromElement(Footer)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PaletteRow row) Run(row.Item);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var count = Results.Items.Count;
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Hide();
                e.Handled = true;
                break;
            case VirtualKey.Down when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex + 1) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                UpdateFooter();
                e.Handled = true;
                break;
            case VirtualKey.Up when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex - 1 + count) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                UpdateFooter();
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                if (Results.SelectedItem is PaletteRow row) Run(row.Item);
                e.Handled = true;
                break;
        }
    }

    private void Run(PaletteItem item)
    {
        if (_engine is null) return;
        Do(_engine.Activate(item.Id), item.KeepOpen);
    }

    /// <summary>The Windows side of an effect (crates/menew-ffi/include/menew.h): menew-core did the rest.</summary>
    private void Do(Effect fx, bool keepOpen)
    {
        switch (fx.Type)
        {
            case "copy" when fx.Text is { } text:
                if (CopyToClipboard(text))
                {
                    // like the Mac, confirm it: "Copied: 42" in the footer (read by screen readers), then the palette goes
                    SetFooter(fx.Toast ?? Strings.L("copied_value", text));
                    _hideTimer.Start();
                }
                else
                {
                    Hide();
                }
                break;
            case "paste_text" when fx.Text is { } text:
                Hide();
                if (CopyToClipboard(text)) PasteIntoPreviousApp();
                break;
            case "open_uri" when fx.Uri is { } uri:
                if (!keepOpen) Hide();
                Open(uri);
                break;
            case "launch_app" when fx.AppId is { } target:
                if (!keepOpen) Hide();
                try
                {
                    AppIndex.Launch(target);
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    Log.Write("palette", $"could not open {target}: {ex.Message}");
                }
                break;
            case "show" when fx.Text is { } text:
                SetFooter(text);
                break;
            case "notify" when fx.Text is { } text:
                if (!keepOpen) Hide();
                _notify(text, fx.Detail ?? "");
                break;
            case "fill_query" when fx.Text is { } text:
                Query.Text = text;
                Query.SelectionStart = text.Length;
                break;
            case "fetch_rate" when fx.From is { } from && fx.To is { } to:
                FetchRate(from, to);
                break;
            case "refresh":
                Refresh();
                break;
            case "quit":
                Hide();
                _quit();
                break;
            case "command":
                // the engine leaves out rows this build cannot run; a newer core could still send one
                SetFooter(Strings.L("not_yet_windows"));
                break;
        }
    }

    /// <summary>Enter on a currency conversion: the one network request of the palette, off the UI thread.</summary>
    private void FetchRate(string from, string to)
    {
        SetFooter(Strings.L("rate_fetching"));
        var fetch = ++_fetches;
        var queue = DispatcherQueue;
        Task.Run(() =>
        {
            var ok = CoreEngine.FetchRate(from, to);
            queue.TryEnqueue(() =>
            {
                // a newer request or a closed palette wins
                if (fetch != _fetches || !AppWindow.IsVisible) return;
                if (ok) Refresh();
                else SetFooter(Strings.L("rate_failed"));
            });
        });
    }

    /// <summary>Snippets and emoji: give the focus back to the app that was in front, then Ctrl+V into it.</summary>
    private void PasteIntoPreviousApp()
    {
        var target = _previousWindow;
        if (target == 0 || !Native.IsWindow(target)) return;
        Native.SetForegroundWindow(target);
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = PasteDelay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!Native.SendPaste()) Log.Write("palette", "could not send Ctrl+V");
        };
        timer.Start();
    }

    private static void Open(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write("palette", $"could not open {uri}: {ex.Message}");
        }
    }

    /// <summary>
    /// The clipboard can be held open by another app for a moment (CLIPBRD_E_CANT_OPEN): try a few times,
    /// then give up quietly instead of crashing. True when the value is on the clipboard.
    /// </summary>
    private static bool CopyToClipboard(string value)
    {
        const int Attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var data = new DataPackage();
                data.SetText(value);
                Clipboard.SetContent(data);
                Clipboard.Flush();
                return true;
            }
            catch (COMException ex) when (attempt < Attempts)
            {
                Log.Write("palette", $"clipboard busy ({ex.HResult:X8}), retrying");
                Thread.Sleep(50);
            }
            catch (COMException ex)
            {
                Log.Write("palette", $"could not copy to the clipboard: {ex.Message}");
                return false;
            }
        }
    }
}
