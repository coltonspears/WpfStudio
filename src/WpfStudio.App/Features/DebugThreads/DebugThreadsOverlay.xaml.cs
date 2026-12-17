using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.DebugThreads;

public partial class DebugThreadsOverlay : UserControl
{
    public DebugThreadsOverlay()
    {
        InitializeComponent();
        // Rows come in group order; without grouping every row has the same empty title, whose header is hidden.
        ThreadList.Items.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DebugThreadsRow.GroupTitle)));
    }
}
