using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfStudio.App.Features.Compare;

/// <summary>Hosts the shared diff view for a comparison; each side's button opens a menu of what it can change to.</summary>
public partial class CompareView : UserControl
{
    public CompareView() => InitializeComponent();

    private void ShowLeftChoices(object sender, RoutedEventArgs e) => ShowChoices(LeftChoiceButton, left: true);
    private void ShowRightChoices(object sender, RoutedEventArgs e) => ShowChoices(RightChoiceButton, left: false);

    // Built when it opens, so it lists the tabs that are open now.
    private void ShowChoices(Button button, bool left)
    {
        if (DataContext is not CompareSessionViewModel session) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var choices = session.ChoicesFor(left);
        if (choices.Count > 1) menu.Items.Add(new MenuItem { Header = "Open files", IsEnabled = false });
        foreach (var choice in choices)
        {
            if (choices.Count > 1 && ReferenceEquals(choice, choices[^1])) menu.Items.Add(new Separator());
            var item = new MenuItem { Header = choice.Label, ToolTip = choice.Detail.Length > 0 ? choice.Detail : null };
            item.Click += (_, _) => session.Choose(choice);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
