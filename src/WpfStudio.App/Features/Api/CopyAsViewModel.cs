using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Export;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// "Copy as": a tab's request as a curl, PowerShell, C#, JavaScript or Python snippet, or as a grpcurl command.
/// </summary>
public sealed partial class CopyAsViewModel : ObservableObject
{
    private readonly ApiClientViewModel _owner;
    private readonly ApiRequestTabViewModel _tab;

    internal CopyAsViewModel(ApiClientViewModel owner, ApiRequestTabViewModel tab)
    {
        _owner = owner;
        _tab = tab;
    }

    /// <summary>
    /// The languages to choose from. A gRPC request is always a grpcurl command.
    /// </summary>
    public IReadOnlyList<Choice<SnippetTarget>> Targets { get; } =
        [.. RequestSnippets.Targets.Select(entry => new Choice<SnippetTarget>(entry.Target, entry.Label))];

    /// <summary>
    /// The language the request is written in.
    /// </summary>
    [ObservableProperty]
    public partial SnippetTarget Target { get; set; } = SnippetTarget.CurlBash;

    /// <summary>
    /// Credentials and secret variables are copied instead of being left as placeholders.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldIncludeCredentials { get; set; }

    [RelayCommand]
    private void Copy()
    {
        if (_tab.Body.IsGrpc)
        {
            _owner.CopyGrpcurl(_tab, ShouldIncludeCredentials);
        }
        else
        {
            _owner.CopyAs(_tab, Target, ShouldIncludeCredentials);
        }
    }

    [RelayCommand]
    private void CopyCurl() => _owner.CopyCurl(_tab);
}
