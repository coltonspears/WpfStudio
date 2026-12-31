using System.Windows.Controls;

namespace WpfStudio.App.Features.Agents.Conversations;

/// <summary>
/// What a tab shows that was brought back with its solution and not resumed yet.
/// </summary>
public partial class RestoredSessionView : UserControl
{
    /// <summary>
    /// Creates the view.
    /// </summary>
    public RestoredSessionView() => InitializeComponent();
}
