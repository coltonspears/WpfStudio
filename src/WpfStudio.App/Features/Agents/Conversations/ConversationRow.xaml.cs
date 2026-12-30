using System.Windows.Controls;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// One conversation in a list: its title, who held it and when, and its menu.
/// </summary>
public partial class ConversationRow : UserControl
{
    /// <summary>
    /// Creates the view.
    /// </summary>
    public ConversationRow() => InitializeComponent();
}
