using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.RegexWorkbench;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The regular expression workbench, opened from the Tools menu, from the palette, or with the C# string literal at the caret.
/// It is created when first used; building it does no work, and nothing is evaluated until it opens.
/// </summary>
public sealed partial class ShellViewModel : IRegexWorkbenchHost
{
    public RegexWorkbenchViewModel RegexWorkbench => field ??= new(this, _clipboard);

    string? IRegexWorkbenchHost.WorkspacePath => Workspace?.Path;
    EditorViewModel? IRegexWorkbenchHost.ActiveEditor => ActiveDocument;
    string IRegexWorkbenchHost.DataDirectory => _paths.DataDirectory;
    CancellationToken IRegexWorkbenchHost.Lifetime => _lifetime.Token;
    void IRegexWorkbenchHost.ShowStatus(string status) => Status = status;

    void IRegexWorkbenchHost.RegexWorkbenchOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (RegexWorkbench.IsOpen) Designer.IsOverlayOpen = true;
    }

    [RelayCommand]
    private Task OpenRegexWorkbenchAsync() => GuardAsync(RegexWorkbench.OpenAsync);

    [RelayCommand]
    private Task OpenRegexAtCaretAsync() => GuardAsync(RegexWorkbench.OpenFromCaretAsync);
}
