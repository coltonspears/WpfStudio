using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.ApiLoad;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools › API load run: the API client's requests sent from many users at once. Made the first time the overlay's host
/// asks for it; nothing is loaded until the overlay opens.
/// </summary>
public sealed partial class ShellViewModel
{
    public ApiLoadViewModel ApiLoad => field ??= new(Features.ApiClient, _clipboard, _files, System.IO.Path.Combine(_paths.DataDirectory, "api-load"), () => Workspace?.Path);

    [RelayCommand]
    private Task OpenApiLoadRunAsync() => GuardAsync(ApiLoad.OpenAsync);
}
