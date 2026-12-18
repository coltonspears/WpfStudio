using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.AppKeys;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>WPF > Keyboard map of this app…: the overlay of the keys of the app the solution builds, and its host.</summary>
public sealed partial class ShellViewModel : IAppKeysHost
{
    private AppKeysViewModel? _appKeys;

    /// <summary>The overlay's model, made when first asked for; it does no work until it is opened.</summary>
    public AppKeysViewModel AppKeys
    {
        get
        {
            if (_appKeys is not null) return _appKeys;
            var keys = new AppKeysViewModel(this);
            _appKeys = keys;
            keys.OpenChanged += () =>
            {
                UpdateDesignerOverlay();
                if (keys.IsOpen) Designer.IsOverlayOpen = true;
            };
            // The designer's native preview draws above WPF content. Another overlay closing over this one must not bring it back
            // while this one stays open.
            Designer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Designer.IsOverlayOpen) && keys.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
            return keys;
        }
    }

    /// <summary>Opens the keyboard map and reads the solution's WPF projects.</summary>
    [RelayCommand]
    private Task OpenAppKeysAsync() => GuardAsync(() => AppKeys.ShowAsync());

    IUiDispatcher IAppKeysHost.UiDispatcher => _dispatcher;
    IReadOnlyList<WorkspaceProject> IAppKeysHost.LoadedProjects => Projects.ToArray();
    bool IAppKeysHost.CopyText(string text) => _clipboard.TrySetText(text);
}
