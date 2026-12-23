using System.Windows;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Showcase;

/// <summary>Opens a window for every showcase the shell starts, brings an open one to the front, and closes them with the main window.</summary>
internal sealed class ShowcaseWindows
{
    private readonly Dictionary<ShowcaseViewModel, ShowcaseWindow> _windows = [];
    private readonly ShellViewModel _shell;

    private ShowcaseWindows(ShellViewModel shell) => _shell = shell;

    public static void Attach(Window main, ShellViewModel shell)
    {
        var windows = new ShowcaseWindows(shell);
        shell.ShowcaseRequested += windows.Show;
        main.Closed += (_, _) =>
        {
            shell.ShowcaseRequested -= windows.Show;
            foreach (var window in windows._windows.Values.ToArray()) window.Close();
        };
    }

    private void Show(ShowcaseViewModel showcase)
    {
        if (_windows.TryGetValue(showcase, out var open))
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var window = new ShowcaseWindow { DataContext = showcase };
        _windows.Add(showcase, window);
        _shell.Theme.Track(window);
        window.Closed += (_, _) =>
        {
            _windows.Remove(showcase);
            window.DataContext = null;
            _shell.CloseShowcase(showcase);
        };
        window.Show();
    }
}
