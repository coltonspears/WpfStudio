using System.Windows.Controls;

namespace WpfStudio.App.Features.Session;

/// <summary>Reopening a solution's tabs when it opens and keeping them per Git branch, on the "Files and saving" settings page.</summary>
public partial class SessionSettingsView : UserControl
{
    public SessionSettingsView() => InitializeComponent();
}
