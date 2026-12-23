using System.Windows;
using System.Windows.Threading;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // View-only chrome: caption buttons, maximized bounds and Snap Layouts on the maximize button.
        _ = new TitleBarController(this, TitleBar.MaximizeButton, Root);
        // A UserControl's names stay in its own scope; these are looked up on the window.
        RegisterName(nameof(TitleBar.MaximizeButton), TitleBar.MaximizeButton);
        RegisterName(nameof(SolutionExplorer.ExplorerTree), SolutionExplorer.ExplorerTree);
        RegisterName(nameof(WorkspaceSearch.SearchBox), WorkspaceSearch.SearchBox);
        DataContextChanged += (_, args) =>
        {
            if (args.OldValue is ShellViewModel previous) previous.ShutdownRequested -= CloseWithoutAsking;
            if (args.NewValue is not ShellViewModel shell) return;
            shell.Theme.Track(this);
            shell.ShutdownRequested += CloseWithoutAsking;
            Features.Showcase.ShowcaseWindows.Attach(this, shell);
            // The user's shortcuts and Visual Studio's two-key ones, put on the key bindings below once the window has loaded.
            Features.Keymap.WindowKeymap.Attach(this, shell.Keymap);
        };
    }

    /// <summary>
    /// Shows the window once its bindings have attached. They were made while the window had no data context, and WPF
    /// attaches such bindings later, from the dispatcher. Shown before that, the window is laid out and drawn once as if
    /// nothing were bound: every overlay and every settings page visible, and no text in place.
    /// </summary>
    public async Task ShowWhenBoundAsync()
    {
        // WPF queued the attaching at this priority when the markup was read, so it runs before this continues.
        await Dispatcher.Yield(DispatcherPriority.DataBind);
        Show();
    }

    /// <summary>For an update: the shell has already asked about unsaved work, so the close guard must not ask again.</summary>
    private void CloseWithoutAsking()
    {
        Behaviors.Interaction.SetCloseGuard(this, null);
        Close();
    }
}
