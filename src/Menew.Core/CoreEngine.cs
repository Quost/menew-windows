using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Menew.Core;

/// <summary>An installed app as the Start menu lists it.</summary>
/// <param name="Name">The name shown ("Microsoft Teams").</param>
/// <param name="Target">What is opened: a <c>.lnk</c>/<c>.url</c> path or a <c>shell:AppsFolder\…</c> id.</param>
/// <param name="Keywords">Extra words to match (the folder, the package name...).</param>
public sealed record AppEntry(string Name, string Target, string Keywords = "");

/// <summary>The icon of a row: a freedesktop icon name, a glyph (emoji) or the app's own icon.</summary>
public sealed record RowIcon(string? Symbol, string? Glyph, bool IsApp);

/// <summary>One row of the palette, as menew-core made it (crates/menew-ffi/include/menew.h).</summary>
public sealed record PaletteItem(string Id, string Kind, string KindLabel, string Title, string? Subtitle, RowIcon Icon, string? Shortcut, bool KeepOpen);

/// <summary>What the app does after Enter on a row; menew-core already did Menew's own part (menew.h, "Effect").</summary>
public sealed record Effect(string Type, string? Text = null, string? Toast = null, string? Uri = null, string? AppId = null,
    string? Detail = null, string? From = null, string? To = null, string? Id = null)
{
    public static readonly Effect None = new("none");
}

/// <summary>A timer or alarm that ended: a notification to show.</summary>
public sealed record DueTimer(long Id, string Title, string Body);

/// <summary>The countdown of the running timers, for the tray tooltip.</summary>
public sealed record TrayStatus(string Text, string Tooltip);

/// <summary>
/// The palette engine: menew-core, the Rust core shared with Menew for Linux, through <c>menew_ffi</c> (its C ABI,
/// <c>crates/menew-ffi</c>). Search, the calculator, conversions, time zones, timers, text tools, recents and the
/// 5 languages all live there; this side scans the apps and does what an <see cref="Effect"/> asks. Use one
/// engine from one thread.
/// </summary>
public sealed partial class CoreEngine : IDisposable
{
    public const uint AbiVersion = 1;
    private const int MaxClipboardChars = 100_000;

    private nint _handle;

    /// <param name="lang">The UI language; the core translates its rows.</param>
    /// <param name="recentsPath">The file of the recent picks, or null to keep them in memory.</param>
    /// <exception cref="DllNotFoundException">menew_ffi is not next to the app.</exception>
    /// <exception cref="InvalidOperationException">menew_ffi is from another version.</exception>
    public CoreEngine(Language lang, string? recentsPath)
    {
        var abi = Ffi.menew_abi_version();
        if (abi != AbiVersion) throw new InvalidOperationException($"menew_ffi has ABI {abi}, this app needs {AbiVersion}");
        _handle = Ffi.menew_engine_new(lang.Code(), recentsPath);
        if (_handle == 0) throw new InvalidOperationException("menew_ffi could not start");
    }

    /// <summary>Replace the app list. Returns how many apps the core took.</summary>
    public int SetApps(IEnumerable<AppEntry> apps)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartArray();
            foreach (var a in apps)
            {
                w.WriteStartObject();
                w.WriteString("id", a.Target);
                w.WriteString("name", a.Name);
                w.WriteStartArray("keywords");
                foreach (var k in a.Keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) w.WriteStringValue(k);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return Ffi.menew_engine_set_apps(Handle, Encoding.UTF8.GetString(buffer.ToArray()));
    }

    /// <summary>The rows for the typed text; <paramref name="clipboardText"/> feeds the text tools.</summary>
    public List<PaletteItem> Results(string query, string? clipboardText)
    {
        if (clipboardText is { Length: > MaxClipboardChars }) clipboardText = null;
        var json = Take(Ffi.menew_engine_results(Handle, query, clipboardText));
        var items = new List<PaletteItem>();
        if (json is null) return items;
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var icon = e.TryGetProperty("icon", out var i) && i.ValueKind == JsonValueKind.Object
                ? new RowIcon(Str(i, "symbol"), Str(i, "glyph"), i.TryGetProperty("app", out _))
                : new RowIcon(null, null, false);
            items.Add(new PaletteItem(
                Str(e, "id") ?? "",
                Str(e, "kind") ?? "action",
                Str(e, "kind_label") ?? "",
                Str(e, "title") ?? "",
                Str(e, "subtitle"),
                icon,
                Str(e, "shortcut"),
                e.TryGetProperty("keep_open", out var k) && k.ValueKind == JsonValueKind.True));
        }
        return items;
    }

    /// <summary>Run a row of the last <see cref="Results"/>. <see cref="Effect.None"/> for an unknown id.</summary>
    public Effect Activate(string itemId)
    {
        var json = Take(Ffi.menew_engine_activate(Handle, itemId));
        if (json is null) return Effect.None;
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return new Effect(Str(e, "type") ?? "none", Str(e, "text"), Str(e, "toast"), Str(e, "uri"), Str(e, "app_id"),
            Str(e, "detail"), Str(e, "from"), Str(e, "to"), Str(e, "id"));
    }

    /// <summary>The timers and alarms that ended since the last call (call it about once a second).</summary>
    public List<DueTimer> DueTimers()
    {
        var json = Take(Ffi.menew_engine_due_timers(Handle));
        var list = new List<DueTimer>();
        if (json is null) return list;
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var id = e.TryGetProperty("id", out var v) && v.TryGetInt64(out var n) ? n : 0;
            list.Add(new DueTimer(id, Str(e, "title") ?? "", Str(e, "body") ?? ""));
        }
        return list;
    }

    /// <summary>The countdown for the tray, or null when no timer runs.</summary>
    public TrayStatus? TrayText()
    {
        var json = Take(Ffi.menew_engine_tray_text(Handle));
        if (json is null) return null;
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        if (e.ValueKind != JsonValueKind.Object) return null;
        var text = Str(e, "text") ?? "";
        return new TrayStatus(text, Str(e, "tooltip") ?? text);
    }

    /// <summary>
    /// The exchange rate of a <c>fetch_rate</c> effect: the palette's only network request, made after Enter. Blocks
    /// (up to about 10 s): call it off the UI thread, then search again. True when the rate is now known.
    /// </summary>
    public static bool FetchRate(string from, string to) => Ffi.menew_fetch_rate(from, to);

    private nint Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(CoreEngine));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Copies a string returned by menew_ffi and frees it there.</summary>
    private static string? Take(nint p)
    {
        if (p == 0) return null;
        try
        {
            return Marshal.PtrToStringUTF8(p);
        }
        finally
        {
            Ffi.menew_string_free(p);
        }
    }

    public void Dispose()
    {
        if (_handle == 0) return;
        Ffi.menew_engine_free(_handle);
        _handle = 0;
    }

    /// <summary>The C ABI of crates/menew-ffi/include/menew.h. Strings are UTF-8; returned ones go back to menew_string_free.</summary>
    private static partial class Ffi
    {
        private const string Lib = "menew_ffi";

        [LibraryImport(Lib)]
        internal static partial uint menew_abi_version();

        [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial nint menew_engine_new(string lang, string? recentsPath);

        [LibraryImport(Lib)]
        internal static partial void menew_engine_free(nint engine);

        [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int menew_engine_set_apps(nint engine, string appsJson);

        [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial nint menew_engine_results(nint engine, string? query, string? clipboardText);

        [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial nint menew_engine_activate(nint engine, string itemId);

        [LibraryImport(Lib)]
        internal static partial nint menew_engine_due_timers(nint engine);

        [LibraryImport(Lib)]
        internal static partial nint menew_engine_tray_text(nint engine);

        [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static partial bool menew_fetch_rate(string from, string to);

        [LibraryImport(Lib)]
        internal static partial void menew_string_free(nint s);
    }
}
