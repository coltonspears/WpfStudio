using WpfStudio.Core.Accessibility;

namespace WpfStudio.Shell.Tests;

/// <summary>The accessibility checker's palette commands, its settings overlay, and the report's refusal without a solution.</summary>
public sealed class XamlAccessibilityShellTests
{
    [Fact]
    public async Task ThePaletteOffersTheReportItsMarkdownAndTheSettings()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">accessibility";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Accessibility report" && entry.Category == "XAML");
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Copy accessibility report as Markdown" && entry.Category == "XAML");
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Accessibility checks settings" && entry.Category == "XAML");
        // Nothing to copy before a report has run.
        Assert.False(test.Shell.Accessibility.CopyReportCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheSettingsAreSavedWhereTheWorkerReadsThemAndTheOverlaySuppressesTheNativePreview()
    {
        await using var test = new ShellTestContext();
        var accessibility = test.Shell.Accessibility;
        accessibility.OpenSettingsCommand.Execute(null);
        Assert.True(accessibility.IsOpen);
        Assert.True(accessibility.IsSettingsPage);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal(AccessibilityRules.All.Count, accessibility.Rules.Count);
        Assert.All(accessibility.Rules, rule => Assert.Equal(AccessibilityLevel.Default, rule.Selected.Level));

        var contrast = accessibility.Rules.Single(rule => rule.Id == AccessibilityRules.LowContrast);
        Assert.Equal("Default: Warning below 3:1, otherwise suggestion", contrast.Choices[0].Text);
        contrast.Selected = contrast.Choices.Single(choice => choice.Level == AccessibilityLevel.Off);
        await accessibility.SaveSettingsCommand.ExecuteAsync(null);

        Assert.False(accessibility.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        var saved = XamlAccessibilitySettings.Load(XamlAccessibilitySettings.PathIn(test.Shell.DataFolder));
        Assert.True(saved.Enabled);
        Assert.Equal(AccessibilityLevel.Off, saved.LevelOf(AccessibilityRules.LowContrast));
        Assert.Equal(["WSA009"], saved.Levels.Keys);

        // Opening again shows what was saved; Esc closes without saving.
        accessibility.OpenSettingsCommand.Execute(null);
        Assert.Equal(AccessibilityLevel.Off, accessibility.Rules.Single(rule => rule.Id == AccessibilityRules.LowContrast).Selected.Level);
        accessibility.Enabled = false;
        accessibility.CloseCommand.Execute(null);
        Assert.True(XamlAccessibilitySettings.Load(XamlAccessibilitySettings.PathIn(test.Shell.DataFolder)).Enabled);
    }

    [Fact]
    public async Task AnUnreadableSettingsFileIsNamedOnThePageAndKeptWhenSaved()
    {
        await using var test = new ShellTestContext();
        var path = Path.GetFullPath(XamlAccessibilitySettings.PathIn(test.Shell.DataFolder));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{ \"Levels\": ");
        var accessibility = test.Shell.Accessibility;
        accessibility.OpenSettingsCommand.Execute(null);
        Assert.StartsWith("xaml-accessibility.json could not be read", accessibility.Error, StringComparison.Ordinal);

        await accessibility.SaveSettingsCommand.ExecuteAsync(null);
        Assert.False(accessibility.IsOpen);
        Assert.Equal("{ \"Levels\": ", await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(path)!, "xaml-accessibility.unreadable.json")));
        Assert.Contains("xaml-accessibility.unreadable.json", test.Shell.Status, StringComparison.Ordinal);
        accessibility.OpenSettingsCommand.Execute(null);
        Assert.Null(accessibility.Error);
    }

    [Fact]
    public async Task TheReportNeedsASolution()
    {
        await using var test = new ShellTestContext();
        await test.Shell.Accessibility.RunReportCommand.ExecuteAsync(null);
        Assert.False(test.Shell.Accessibility.IsOpen);
        Assert.Equal("Open a solution or project to check its XAML.", test.Shell.Status);
    }
}
