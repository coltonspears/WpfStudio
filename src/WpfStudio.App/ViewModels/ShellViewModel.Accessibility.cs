using WpfStudio.App.Features.Accessibility;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The XAML accessibility checker's settings and report. The checks themselves run in the language worker with the rest of
/// a file's XAML diagnostics; this is what changes them and what checks the whole solution at once.
/// </summary>
public sealed partial class ShellViewModel : IXamlAccessibilityHost
{
    public XamlAccessibilityViewModel Accessibility => field ??= new(this, _workspace, _clipboard);

    IReadOnlyList<EditorViewModel> IXamlAccessibilityHost.Documents => Documents;
    string IXamlAccessibilityHost.DataDirectory => _paths.DataDirectory;
    void IXamlAccessibilityHost.ShowStatus(string status) => Status = status;

    void IXamlAccessibilityHost.AccessibilitySettingsChanged()
    {
        // The worker reads the settings file again on its next analysis; ask for one everywhere the findings show.
        XamlAnalysis.Request();
        foreach (var editor in Documents.Where(editor => editor.State.Extension == ".xaml").ToArray())
            editor.RefreshAnalysisAsync(_lifetime.Token).Forget(ReportBackgroundFault);
    }

    void IXamlAccessibilityHost.AccessibilityOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (Accessibility.IsOpen) Designer.IsOverlayOpen = true;
    }

    private IEnumerable<PaletteEntry> AccessibilityCommands()
    {
        yield return Command("XAML", "Accessibility report", Accessibility.RunReportCommand, icon: "Eye",
            detail: "Check every XAML file for what screen readers and keyboards cannot use");
        yield return Command("XAML", "Copy accessibility report as Markdown", Accessibility.CopyReportCommand, icon: "Copy");
        yield return Command("XAML", "Accessibility checks settings", Accessibility.OpenSettingsCommand, icon: "Settings",
            detail: "Turn the checker off, or set each rule to off, suggestion or warning");
    }
}
