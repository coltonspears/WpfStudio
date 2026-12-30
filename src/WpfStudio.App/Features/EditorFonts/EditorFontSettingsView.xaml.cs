using System.Windows.Controls;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// The editor's font settings: family, weight, size, line spacing and ligatures. Hosted on the Text editor settings page.
/// </summary>
public partial class EditorFontSettingsView : UserControl
{
    /// <summary>
    /// Creates the view. Its data context is the shell, as on the page that hosts it.
    /// </summary>
    public EditorFontSettingsView() => InitializeComponent();
}
