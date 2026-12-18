using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;

namespace WpfStudio.App.Features.Compare;

/// <summary>
/// A comparison in a window of its own, beside the main window rather than in front of the editor: it stays open while the
/// user edits the file it follows, and several can be open at once. Owned by the main window, so it closes with it and stays
/// above it. Closing the window ends the comparison and stops its watchers.
/// </summary>
public static class CompareWindow
{
    public static void Show(CompareSessionViewModel session, IThemeService? theme)
    {
        var owner = Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault(window => new WindowInteropHelper(window).Handle != 0);
        var window = new Window
        {
            Content = new CompareView(), DataContext = session,
            Width = 1180, Height = 760, MinWidth = 520, MinHeight = 320,
            Owner = owner, ShowInTaskbar = owner is null,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetBinding(Window.TitleProperty, new Binding(nameof(CompareSessionViewModel.Title)));
        window.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        window.InputBindings.Add(new KeyBinding(new RelayCommand(window.Close), Key.Escape, ModifierKeys.None));
        window.Closed += (_, _) => session.Dispose();
        theme?.Track(window);
        window.Show();
    }
}
