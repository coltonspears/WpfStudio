using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.XamlLocalise;

namespace WpfStudio.App.ViewModels;

/// <summary>"Find XAML text to move to resources": the overlay that lists a file's or a project's texts and moves them to a .resx.</summary>
public sealed partial class ShellViewModel
{
    private XamlLocaliseViewModel? _xamlLocalise;

    /// <summary>The overlay's model, made when first asked for; it does no work until it is opened.</summary>
    public XamlLocaliseViewModel XamlLocalise
    {
        get
        {
            if (_xamlLocalise is not null) return _xamlLocalise;
            _xamlLocalise = new(this, ResxEditing);
            _xamlLocalise.OpenChanged += () =>
            {
                UpdateDesignerOverlay();
                if (_xamlLocalise.IsOpen) Designer.IsOverlayOpen = true;
            };
            return _xamlLocalise;
        }
    }

    /// <summary>Opens the overlay on the active XAML file or a loaded project.</summary>
    [RelayCommand]
    private Task FindXamlTextForResourcesAsync() => GuardAsync(() => XamlLocalise.ShowAsync());
}
