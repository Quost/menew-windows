using Menew.Core;

namespace Menew.Core.Tests;

/// <summary>
/// The palette through menew-core (the Rust core shared with Linux, crates/menew-ffi), loaded the way the app
/// loads it. The vectors are the ones the old C# calculator and search had, so the switch keeps their behavior.
/// </summary>
public sealed class EngineTests : IDisposable
{
    private static readonly AppEntry[] Apps =
    [
        new("Firefox", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Firefox.lnk", "Mozilla"),
        new("Microsoft Teams", @"shell:AppsFolder\MSTeams_8wekyb3d8bbwe!MSTeams"),
        new("Calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
    ];

    private readonly CoreEngine _en = NewEngine(Language.En);

    private static CoreEngine NewEngine(Language lang)
    {
        var e = new CoreEngine(lang, null);
        e.SetApps(Apps);
        return e;
    }

    public void Dispose() => _en.Dispose();

    private static string? Calc(CoreEngine e, string q) =>
        e.Results(q, null).FirstOrDefault(i => i.Kind == "calc")?.Title;

    [Fact]
    public void TheAppsAreTakenByTheCore() => Assert.Equal(3, _en.SetApps(Apps));

    [Theory]
    [InlineData("12*7.5", "90")]
    [InlineData("100 / 4 + 15", "40")]
    [InlineData("2 ^ 8", "256")]
    [InlineData("(2 + 3) * 4", "20")]
    [InlineData("200 + 10%", "220")]
    [InlineData("20% of 340", "68")]
    [InlineData("sqrt 16", "4")]
    [InlineData("5!", "120")]
    public void MathComesFirst(string q, string expected)
    {
        var first = _en.Results(q, null)[0];
        Assert.Equal("calc", first.Kind);
        Assert.Equal(expected, first.Title);
    }

    [Fact]
    public void CommaLanguagesUseADecimalComma()
    {
        using var pt = NewEngine(Language.Pt);
        Assert.Equal("1,5", Calc(pt, "3/2"));
        Assert.Equal("68", Calc(pt, "20% de 340"));
    }

    [Theory]
    [InlineData("1/0")]
    [InlineData("(1+")]
    [InlineData("2*")]
    public void InvalidMathIsNoRowAndNeverThrows(string q) => Assert.Null(Calc(_en, q));

    [Fact]
    public void PastedOrDeeplyNestedInputDoesNotCrash()
    {
        Assert.Null(Calc(_en, new string('(', 100_000)));
        Assert.Null(Calc(_en, new string('-', 100_000) + "1"));
        Assert.Equal("2", Calc(_en, new string('(', 50) + "1+1" + new string(')', 50)));
    }

    [Fact]
    public void EnterOnMathCopiesTheValue()
    {
        var calc = _en.Results("2+2", null)[0];
        var fx = _en.Activate(calc.Id);
        Assert.Equal("copy", fx.Type);
        Assert.Equal("4", fx.Text);
        Assert.Equal("Copied: 4", fx.Toast);
    }

    [Theory]
    [InlineData("mt", "Microsoft Teams")]
    [InlineData("fire", "Firefox")]
    [InlineData("mozilla", "Firefox")]
    [InlineData("calc", "Calculator")]
    public void AppsAreFoundLikeOnTheMac(string q, string title) =>
        Assert.Equal(title, _en.Results(q, null).First(i => i.Kind == "app").Title);

    [Fact]
    public void EnterOnAnAppLaunchesItsTarget()
    {
        var app = _en.Results("teams", null).First(i => i.Kind == "app");
        Assert.True(app.Icon.IsApp);
        var fx = _en.Activate(app.Id);
        Assert.Equal("launch_app", fx.Type);
        Assert.Equal(Apps[1].Target, fx.AppId);
    }

    [Fact]
    public void CurrencyAsksTheAppToFetchTheRate()
    {
        var row = _en.Results("100 usd to brl", null)[0];
        var fx = _en.Activate(row.Id);
        Assert.Equal(new Effect("fetch_rate", From: "USD", To: "BRL"), fx);
    }

    [Fact]
    public void TextToolsWorkOnTheClipboard()
    {
        var row = _en.Results("uppercase", "hello").First(i => i.Subtitle == "HELLO");
        var fx = _en.Activate(row.Id);
        Assert.Equal("copy", fx.Type);
        Assert.Equal("HELLO", fx.Text);
    }

    [Fact]
    public void ATimerNotifiesAndShowsInTheTray()
    {
        Assert.Null(_en.TrayText());
        var row = _en.Results("timer 10m tea", null).First(i => i.Id.StartsWith("timer", StringComparison.Ordinal));
        var fx = _en.Activate(row.Id);
        Assert.Equal("notify", fx.Type);
        Assert.Equal("tea", fx.Detail);
        Assert.NotNull(_en.TrayText());
        Assert.Empty(_en.DueTimers());
    }

    [Fact]
    public void UnknownIdsDoNothing() => Assert.Equal(Effect.None, _en.Activate("no-such-row"));

    [Fact]
    public void RowsAreTranslated()
    {
        using var de = NewEngine(Language.De);
        Assert.Equal("Rechner", de.Results("2+2", null)[0].KindLabel);
    }
}

public class StringsTests
{
    [Fact]
    public void EveryKeyIsFilledInAll5LanguagesWithoutEmDash()
    {
        foreach (var (key, texts) in Strings.Table)
        {
            Assert.True(texts.Length == 5, $"{key}: {texts.Length} languages");
            foreach (var t in texts)
            {
                Assert.False(string.IsNullOrWhiteSpace(t), $"{key}: empty text");
                Assert.DoesNotContain('\u2014', t);
            }
            var holes = texts.Select(t => t.Split("{}").Length).Distinct().Count();
            Assert.True(holes == 1, $"{key}: the languages have different placeholders");
        }
    }

    [Fact]
    public void KeysAreUnique() =>
        Assert.Equal(Strings.Table.Length, Strings.Table.Select(r => r.Key).Distinct().Count());

    [Fact]
    public void PlaceholdersAreFilled() =>
        Assert.Equal("Copiado: 42", Strings.Tr("copied_value", Language.Pt, "42"));

    [Theory]
    [InlineData("pt-BR", Language.Pt)]
    [InlineData("de-DE", Language.De)]
    [InlineData("es-419", Language.Es)]
    [InlineData("zh-Hans-CN", Language.Zh)]
    [InlineData("zh-CN", Language.Zh)]
    [InlineData("zh-SG", Language.Zh)]
    [InlineData("zh", Language.Zh)]
    [InlineData("zh-Hans-HK", Language.Zh)]
    // the Chinese strings are Simplified: Traditional Chinese falls back to English
    [InlineData("zh-TW", Language.En)]
    [InlineData("zh-HK", Language.En)]
    [InlineData("zh-MO", Language.En)]
    [InlineData("zh-Hant", Language.En)]
    [InlineData("zh-Hant-TW", Language.En)]
    [InlineData("zh_TW.UTF-8", Language.En)]
    [InlineData("fr-FR", Language.En)]
    public void LanguageFollowsTheCultureName(string code, Language expected) =>
        Assert.Equal(expected, Languages.FromCode(code));
}
