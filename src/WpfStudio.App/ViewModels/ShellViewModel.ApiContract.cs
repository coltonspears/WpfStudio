using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.ApiContract;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools › Check API against OpenAPI… as the shell serves it: the overlay, built the first time it opens, and its host.
/// The last choices are kept per solution in the profile.
/// </summary>
public sealed partial class ShellViewModel : IApiContractHost
{
    /// <summary>The API contract overlay; null until it is first opened.</summary>
    public ApiContractViewModel? ApiContract { get; private set; }

    /// <summary>Tools › Check API against OpenAPI…</summary>
    [RelayCommand]
    private Task OpenApiContractAsync() => GuardAsync(() =>
    {
        if (ApiContract is null)
        {
            // Only the imported copy of a description is read from this store, and that copy is never protected,
            // so the API client's own store and its key are not needed.
            var copies = new ApiStore(Path.Combine(_paths.DataDirectory, "api"), PlainSecretProtector.Instance);
            var contract = ApiContract = new(this, new ApiContractService(Features.ApiClient, copies.LoadSpecificationAsync), _paths.DataDirectory);
            OnPropertyChanged(nameof(ApiContract));
            // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
            Designer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Designer.IsOverlayOpen) && contract.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
        }
        return ApiContract.OpenAsync();
    });

    string? IApiContractHost.WorkspacePath => Workspace?.Path;
    CancellationToken IApiContractHost.Lifetime => _lifetime.Token;

    Task<string?> IApiContractHost.PickDescriptionAsync(string? initialFolder) =>
        _files.OpenFileAsync("Choose an OpenAPI description", "OpenAPI descriptions|*.json;*.yaml;*.yml", initialFolder);

    Task<string?> IApiContractHost.PickSavePathAsync(string title, string filter, string suggestedFileName) =>
        _files.SaveFileAsync(title, filter, suggestedFileName);

    void IApiContractHost.OverlayChanged(bool open)
    {
        if (open) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
    }

    void IApiContractHost.ReportStatus(string status) => Status = status;
}
