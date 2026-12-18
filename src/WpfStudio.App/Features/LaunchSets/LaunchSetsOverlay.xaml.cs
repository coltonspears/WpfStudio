using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfStudio.App.Features.LaunchSets;

public partial class LaunchSetsOverlay : UserControl
{
    public LaunchSetsOverlay()
    {
        InitializeComponent();
        // Each time the editor opens the keyboard goes to the set's name, so Esc and Tab work at once.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => NameBox.Focus());
        };
    }
}
