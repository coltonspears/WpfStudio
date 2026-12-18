using WpfStudio.Contracts;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.App.Features.Workbench;

/// <summary>What the Problems pane's context menu can do with the selected problem: suppress it, set its rule's severity, open its documentation.</summary>
public sealed partial class ProblemsViewModel
{
    /// <summary>True when the selected problem is a C# rule that a suppression or an <c>.editorconfig</c> severity reaches; XAML problems are not.</summary>
    public bool CanConfigureSelected => EditorConfigSeverityWriter.IsCSharpRule(Selected?.Path, Selected?.Id);

    /// <summary>True when the selected problem's rule has a web page to open.</summary>
    public bool HasSelectedHelpLink => IsWebLink(Selected?.HelpLink);

    public static bool IsWebLink(string? link) => Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    partial void OnSelectedChanged(WorkspaceDiagnostic? value)
    {
        OnPropertyChanged(nameof(CanConfigureSelected));
        OnPropertyChanged(nameof(HasSelectedHelpLink));
    }
}
