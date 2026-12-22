using WpfStudio.Contracts;
using WpfStudio.Core.Accessibility;

namespace WpfStudio.Core.Tests;

/// <summary>The contrast arithmetic, the settings file and the report text of the XAML accessibility checker.</summary>
public sealed class AccessibilityTests
{
    [Theory]
    [InlineData("#767676", "#FFFFFF", 4.54)]
    [InlineData("#777777", "#FFFFFF", 4.47)]
    [InlineData("Black", "White", 21.0)]
    [InlineData("#FFF", "#FFFFFF", 1.0)]
    public void ContrastIsTheWcagRatioOfRelativeLuminances(string first, string second, double expected)
    {
        Assert.True(WcagContrast.TryParse(first, out var a));
        Assert.True(WcagContrast.TryParse(second, out var b));
        Assert.Equal(expected, Math.Floor(WcagContrast.Ratio(a, b) * 100) / 100, 2);
        Assert.Equal(WcagContrast.Ratio(a, b), WcagContrast.Ratio(b, a), 10);
    }

    [Fact]
    public void RatiosAreShownRoundedDownSoABorderlineColourIsNeverShownAsPassing() =>
        // #777 on white is 4.478:1; rounding to the nearest would show 4.48, rounding to one place 4.5, which passes.
        Assert.Equal("4.47:1", WcagContrast.Format(WcagContrast.Ratio(new(255, 0x77, 0x77, 0x77), new(255, 255, 255, 255))));

    [Theory]
    [InlineData(12, false, false)]
    [InlineData(18.66, false, false)]
    [InlineData(18.66, true, true)]
    [InlineData(18, true, false)]
    [InlineData(24, false, true)]
    public void LargeTextIsEighteenPointOrFourteenPointBoldInDeviceIndependentPixels(double size, bool bold, bool large)
    {
        Assert.Equal(large, WcagContrast.IsLargeText(size, bold));
        Assert.Equal(large ? 3.0 : 4.5, WcagContrast.Minimum(size, bold));
    }

    [Theory]
    [InlineData("#abc", 255, 0xAA, 0xBB, 0xCC)]
    [InlineData("#8abc", 0x88, 0xAA, 0xBB, 0xCC)]
    [InlineData(" #102030 ", 255, 0x10, 0x20, 0x30)]
    [InlineData("#80102030", 0x80, 0x10, 0x20, 0x30)]
    [InlineData("CornflowerBlue", 255, 0x64, 0x95, 0xED)]
    [InlineData("transparent", 0, 255, 255, 255)]
    public void ColoursAreReadAsXamlWritesThem(string text, int a, int r, int g, int b)
    {
        Assert.True(WcagContrast.TryParse(text, out var color));
        Assert.Equal(new XamlColor((byte)a, (byte)r, (byte)g, (byte)b), color);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGG")]
    [InlineData("sc#1,0,0,0")]
    [InlineData("{StaticResource Accent}")]
    [InlineData("NotAColour")]
    public void AnythingElseIsNotAKnownColour(string? text) => Assert.False(WcagContrast.TryParse(text, out _));

    [Fact]
    public void ColoursAreWrittenBackWithAlphaOnlyWhenTheyAreTranslucent()
    {
        Assert.Equal("#102030", new XamlColor(255, 0x10, 0x20, 0x30).ToString());
        Assert.Equal("#80102030", new XamlColor(0x80, 0x10, 0x20, 0x30).ToString());
    }

    [Fact]
    public void EveryRuleHasAnIdTitleAndDefault()
    {
        Assert.Equal(Enumerable.Range(1, 10).Select(number => $"WSA{number:D3}"), AccessibilityRules.All.Select(rule => rule.Id));
        Assert.All(AccessibilityRules.All, rule => Assert.False(string.IsNullOrWhiteSpace(rule.Title)));
        Assert.All(AccessibilityRules.All, rule => Assert.NotEqual(AccessibilityLevel.Default, rule.DefaultLevel));
        Assert.True(AccessibilityRules.IsAccessibilityDiagnostic("WSA009"));
        Assert.False(AccessibilityRules.IsAccessibilityDiagnostic("WSX001"));
        Assert.Null(AccessibilityRules.Find("WSA011"));
    }

    [Fact]
    public void LevelsOverrideTheRulesOwnSeverityAndTheSwitchSilencesEveryRule()
    {
        var settings = new XamlAccessibilitySettings { Levels = { ["WSA001"] = AccessibilityLevel.Warning, ["WSA009"] = AccessibilityLevel.Suggestion, ["WSA005"] = AccessibilityLevel.Off } };
        Assert.Equal("Warning", settings.Severity("WSA001", "Info"));
        Assert.Equal("Info", settings.Severity("WSA009", "Warning"));
        Assert.Null(settings.Severity("WSA005", "Warning"));
        Assert.Equal("Info", settings.Severity("WSA002", "Info"));
        Assert.Equal("Warning", new XamlAccessibilitySettings().Severity("WSA009", "Warning"));

        settings.Enabled = false;
        Assert.All(AccessibilityRules.All, rule => Assert.Null(settings.Severity(rule.Id, "Warning")));
    }

    [Fact]
    public void SettingsSurviveTheirFileAndForgetWhatTheyDoNotKnow()
    {
        var settings = new XamlAccessibilitySettings { Enabled = false, Levels = { ["WSA003"] = AccessibilityLevel.Off, ["WSA006"] = AccessibilityLevel.Default } };
        var read = XamlAccessibilitySettings.Parse(settings.ToJson());
        Assert.False(read.Enabled);
        Assert.Equal(AccessibilityLevel.Off, read.LevelOf("WSA003"));
        Assert.Equal(settings.Stamp, read.Stamp);
        Assert.Equal("off;WSA003=Off", read.Stamp);
        Assert.Contains("\"Off\"", settings.ToJson(), StringComparison.Ordinal);

        var odd = XamlAccessibilitySettings.Parse("""{ "Enabled": true, "Levels": { "WSA999": "Off", "WSA004": "Warning" } }""");
        Assert.Equal(["WSA004"], odd.Levels.Keys);
        Assert.True(XamlAccessibilitySettings.Parse("not json").Enabled);
        Assert.True(XamlAccessibilitySettings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.json")).Enabled);
        Assert.Equal("on", new XamlAccessibilitySettings().Stamp);
    }

    [Fact]
    public async Task SettingsAreSavedWhereTheWorkerReadsThem()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudioTests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = XamlAccessibilitySettings.PathIn(folder);
            Assert.Equal(Path.Combine(folder, "xaml-accessibility.json"), path);
            await new XamlAccessibilitySettings { Levels = { ["WSA010"] = AccessibilityLevel.Warning } }.SaveAsync(path);
            Assert.Equal(AccessibilityLevel.Warning, XamlAccessibilitySettings.Load(path).LevelOf("WSA010"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AnUnreadableSettingsFileIsReportedAndKeptBeforeSaveReplacesIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudioTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var path = XamlAccessibilitySettings.PathIn(folder);
            const string damaged = """{ "Enabled": false, "Levels": { "WSA004": "Off", """;
            await File.WriteAllTextAsync(path, damaged);
            var loaded = XamlAccessibilitySettings.Load(path, out var problem);
            Assert.NotNull(problem);
            Assert.True(loaded.Enabled);

            var kept = await new XamlAccessibilitySettings().SaveAsync(path);
            Assert.Equal(Path.Combine(folder, "xaml-accessibility.unreadable.json"), kept);
            Assert.Equal(damaged, await File.ReadAllTextAsync(kept!));
            // A second damaged file does not replace the first copy.
            await File.WriteAllTextAsync(path, "null");
            XamlAccessibilitySettings.Load(path, out problem);
            Assert.NotNull(problem);
            Assert.Equal(Path.Combine(folder, "xaml-accessibility.unreadable-2.json"), await new XamlAccessibilitySettings().SaveAsync(path));
            Assert.Equal(damaged, await File.ReadAllTextAsync(kept!));
            // A file that reads is replaced without a copy, and a missing one reports nothing.
            Assert.Null(await new XamlAccessibilitySettings { Enabled = false }.SaveAsync(path));
            XamlAccessibilitySettings.Load(path, out problem);
            Assert.Null(problem);
            XamlAccessibilitySettings.Load(Path.Combine(folder, "missing.json"), out problem);
            Assert.Null(problem);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheReportCountsByRuleAndProjectAndListsWarningsFirst()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Shop"));
        WorkspaceDiagnostic Finding(string id, string severity, string file, int line, string project) =>
            new(id, $"Message {id} at {line}", severity, Path.Combine(root, file), line, 1, 0, 1, Path.Combine(root, project + ".csproj"), project);
        var findings = new[]
        {
            Finding("WSA001", "Info", "Views/Main.xaml", 12, "Shop"),
            Finding("WSA009", "Warning", "Views/Main.xaml", 40, "Shop"),
            Finding("WSA001", "Info", "Views/About.xaml", 3, "Shop"),
            Finding("WSA005", "Warning", "Controls/Pager.xaml", 7, "Shop.Controls"),
            Finding("CS0103", "Error", "Views/Main.xaml", 1, "Shop"),
        };
        var text = AccessibilityReport.Build(findings, [new("Shop", 4, 0), new("Shop.Controls", 2, 1, Partial: true)], root,
            new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero)).ReplaceLineEndings("\n");

        Assert.StartsWith("# XAML accessibility report\n\nChecked 6 XAML files in 2 projects on 2026-12-17 09:30. 4 findings: 2 warnings, 2 suggestions.\n", text);
        Assert.Contains("1 file could not be checked", text);
        Assert.Contains("| WSA001 | " + AccessibilityRules.Find("WSA001")!.Title + " | 0 | 2 |", text);
        Assert.Contains("| WSA009 | " + AccessibilityRules.Find("WSA009")!.Title + " | 1 | 0 |", text);
        Assert.DoesNotContain("WSA002 |", text);
        Assert.DoesNotContain("CS0103", text);
        Assert.Contains("| Shop | 4 | 1 | 2 |  |", text);
        Assert.Contains("| Shop.Controls | 2 | 1 | 0 | 1 file not checked |", text);
        var lines = text.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(
        [
            "- Controls/Pager.xaml(7): Message WSA005 at 7 (WSA005)",
            "- Views/Main.xaml(40): Message WSA009 at 40 (WSA009)",
            "- Views/About.xaml(3): Message WSA001 at 3 (WSA001)",
            "- Views/Main.xaml(12): Message WSA001 at 12 (WSA001)",
        ], lines);
        Assert.True(text.IndexOf("## Warnings (2)", StringComparison.Ordinal) < text.IndexOf("## Suggestions (2)", StringComparison.Ordinal));
    }

    [Fact]
    public void AnEmptyOrStoppedReportSaysSo()
    {
        var text = AccessibilityReport.Build([], [new("Shop", 3, 0)], null, new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero), cancelled: true);
        Assert.Contains("Stopped before the end: Checked 3 XAML files in 1 project on 2026-12-17 09:30. Nothing found.", text);
        Assert.DoesNotContain("## Warnings", text);
        Assert.Contains("| | Nothing found | 0 | 0 |", text);
    }
}
