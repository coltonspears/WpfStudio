using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

public sealed class XamlCleanupReportTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Shop");
    private static readonly string Styles = Path.Combine(Folder, "App", "Styles.xaml");

    private static XamlCleanupFinding[] Findings() =>
    [
        new(XamlCleanupKinds.WillFail, "Certain", "Late", Styles, "App", 3, 9, 40, 4, "'Late' is declared further down, at line 7.", "Move the declaration above this use, or use DynamicResource.",
            RelatedPath: Styles, RelatedLine: 7),
        new(XamlCleanupKinds.UnusedResource, "Likely", "Spa`re", Styles, "App", 5, 22, 80, 5, "Nothing uses this SolidColorBrush.", "Remove it.", "HASH", 70, 30),
    ];

    [Fact]
    public void MarkdownListsFindingsByKindThenFileWithWhatWasNotSeen()
    {
        var text = XamlCleanupReport.Markdown(Findings(), "12 XAML files, 1 project, 0.4 s · 2 findings", ["1 XAML file could not be read"], Folder);
        Assert.StartsWith("# XAML cleanup", text);
        Assert.Contains("- 1 XAML file could not be read", text);
        Assert.Contains(XamlCleanupReport.Blind, text);
        Assert.True(text.IndexOf("## Will fail at run time (1)", StringComparison.Ordinal) < text.IndexOf("## Unused resources (1)", StringComparison.Ordinal));
        Assert.Contains("### App/Styles.xaml", text);
        Assert.Contains("- Line 3, `Late` (Certain): 'Late' is declared further down, at line 7. Move the declaration above this use, or use DynamicResource.", text);
        // A backtick in a key cannot end the code span early.
        Assert.Contains("`Spa're` (Likely)", text);
    }

    [Fact]
    public void JsonCarriesRelativePathsAndWhetherAFindingCanBeRemoved()
    {
        using var json = JsonDocument.Parse(XamlCleanupReport.Json(Findings(), "summary", null, Folder));
        var findings = json.RootElement.GetProperty("findings");
        Assert.Equal(2, findings.GetArrayLength());
        Assert.Equal("App/Styles.xaml", findings[0].GetProperty("path").GetString());
        Assert.Equal(7, findings[0].GetProperty("related").GetProperty("line").GetInt32());
        Assert.False(findings[0].GetProperty("removable").GetBoolean());
        Assert.True(findings[1].GetProperty("removable").GetBoolean());
        Assert.Equal("Unused resources", findings[1].GetProperty("title").GetString());
        Assert.Contains(XamlCleanupReport.Blind, json.RootElement.GetProperty("limits").EnumerateArray().Select(limit => limit.GetString()));
    }

    [Fact]
    public void AnIgnoreNamesTheKindTheFileAndTheKeyButNotTheLine()
    {
        var finding = Findings()[1];
        Assert.Equal("UnusedResource|App/Styles.xaml|Spa`re", XamlCleanupReport.IgnoreKey(finding, Folder));
        Assert.Equal(XamlCleanupReport.IgnoreKey(finding, Folder), XamlCleanupReport.IgnoreKey(finding with { Line = 40, Start = 900 }, Folder));
        // Outside the workspace folder the full path is kept.
        var outside = Path.Combine(Path.GetTempPath(), "Elsewhere", "Theme.xaml");
        Assert.Equal(outside.Replace('\\', '/'), XamlCleanupReport.Relative(outside, Folder));
    }
}
