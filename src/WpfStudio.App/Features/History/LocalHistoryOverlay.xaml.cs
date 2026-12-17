using System.Windows.Controls;
using System.Windows.Data;

namespace WpfStudio.App.Features.History;

public partial class LocalHistoryOverlay : UserControl
{
    public LocalHistoryOverlay()
    {
        InitializeComponent();
        // Versions are listed newest first, so the days appear newest first too.
        Versions.Items.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LocalHistoryItem.Day)));
    }
}
