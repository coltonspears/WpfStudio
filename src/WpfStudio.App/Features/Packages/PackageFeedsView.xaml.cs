using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// The Package sources tab. A PasswordBox cannot be bound, by design, so its text is handed to the view model as it changes and the box is
/// emptied when the view model says so. Leaving the tab empties it too, so a password is never kept by a view nobody sees.
/// </summary>
public partial class PackageFeedsView : UserControl
{
    private PackageFeedsViewModel? _model;

    public PackageFeedsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as PackageFeedsViewModel);
        _model?.Shown(true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        PasswordInput.Clear();
        _model?.SetPassword(null);
        _model?.Shown(false);
        // The view model outlives this view; its event must not keep the view alive.
        Attach(null);
    }

    private void Attach(PackageFeedsViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.PasswordCleared -= ClearPassword;
        _model = model;
        if (_model is not null) _model.PasswordCleared += ClearPassword;
    }

    private void ClearPassword() => PasswordInput.Clear();

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => _model?.SetPassword(PasswordInput.Password);
}
