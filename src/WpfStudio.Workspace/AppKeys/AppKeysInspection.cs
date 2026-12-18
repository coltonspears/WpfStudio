using WpfStudio.Workspace.Xaml;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>
/// The keyboard rules in Problems, for one XAML file: what the file proves on its own. A gesture WPF refuses or cannot read, a
/// letter bound without a modifier, the same gesture bound twice, a menu text that contradicts its command or the binding of
/// its gesture, a binding a control inside its scope handles first, and a top-level menu item without an access key. Whether
/// a menu text matches nothing needs the code and the other files, so only the keyboard map reports that.
/// </summary>
internal static class AppKeysInspection
{
    private static readonly string[] Markers = ["KeyBinding", "MouseBinding", "MenuItem"];

    internal static IEnumerable<XamlInspections.Finding> Inspect(IReadOnlyList<Element> elements, string text, CancellationToken token)
    {
        if (!Markers.Any(marker => text.Contains(marker, StringComparison.Ordinal))) return [];
        var scan = AppKeysXamlScanner.Scan("", text, elements, token);
        return AppKeysAnalyzer.ForFile(scan, token).Select(finding => new XamlInspections.Finding(finding.Id, $"{finding.Message} {finding.Hint}", finding.Start, finding.Length, finding.Severity));
    }
}
