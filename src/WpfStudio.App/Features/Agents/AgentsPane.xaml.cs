using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Agents;

public partial class AgentsPane : UserControl
{
    private CodingAgentsViewModel? _model;

    public AgentsPane()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as CodingAgentsViewModel);
        Unloaded += (_, _) => Follow(null);
        Loaded += (_, _) => Follow(DataContext as CodingAgentsViewModel);
    }

    private void Follow(CodingAgentsViewModel? model)
    {
        if (ReferenceEquals(_model, model)) return;
        if (_model is not null) _model.FocusRequested -= FocusTerminal;
        _model = model;
        if (_model is not null) _model.FocusRequested += FocusTerminal;
    }

    private void ShowPrompts(object sender, RoutedEventArgs e)
    {
        if (PromptsButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = PromptsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>After a hand-over, puts the keyboard in the session's terminal, so the user can add to the prompt and press Enter.</summary>
    private void FocusTerminal(AgentSessionViewModel session) => _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (!ReferenceEquals(SessionTabs.SelectedItem, session)) return;
        if (Find<TerminalSurface>(SessionTabs) is { Content: UIElement view }) view.Focus();
    });

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
