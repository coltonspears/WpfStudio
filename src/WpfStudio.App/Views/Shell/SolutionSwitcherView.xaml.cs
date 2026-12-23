using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfStudio.App.Views.Shell;

/// <summary>The list of the solution switcher. The keyboard stays in the filter box; Up, Down and Enter work on the list from there.</summary>
public partial class SolutionSwitcherView : UserControl
{
    public SolutionSwitcherView()
    {
        InitializeComponent();
        // Raised each time the popup opens. The focus waits until the popup's window has the keyboard.
        Loaded += (_, _) => _ = Dispatcher.BeginInvoke(() => Keyboard.Focus(FilterBox), DispatcherPriority.Input);
    }
}
