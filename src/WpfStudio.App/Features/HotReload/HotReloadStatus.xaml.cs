using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.HotReload;

/// <summary>
/// The Hot Reload chip and restart banner of the run toolbar. It also gives Shift+F5 to Hot Reload while it runs without the
/// debugger: the window binds Shift+F5 to Stop debugging, which has nothing to stop then.
/// </summary>
public partial class HotReloadStatus : UserControl
{
    private Window? _window;

    public HotReloadStatus()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_window is not null) return;
            _window = Window.GetWindow(this);
            if (_window is not null) _window.PreviewKeyDown += WindowPreviewKeyDown;
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.PreviewKeyDown -= WindowPreviewKeyDown;
            _window = null;
        };
    }

    private void WindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F5 || Keyboard.Modifiers != ModifierKeys.Shift) return;
        if (DataContext is not ShellViewModel { HotReload.IsRunning: true, Debugger.IsActive: false } shell) return;
        shell.StopHotReloadCommand.Execute(null);
        e.Handled = true;
    }
}
