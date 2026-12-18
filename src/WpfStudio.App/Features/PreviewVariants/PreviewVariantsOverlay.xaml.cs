using System.Windows.Controls;

namespace WpfStudio.App.Features.PreviewVariants;

/// <summary>The choices for the grid of variants, and the tiles or one tile zoomed. DataContext: <see cref="PreviewVariantsViewModel"/>.</summary>
public partial class PreviewVariantsOverlay : UserControl
{
    public PreviewVariantsOverlay() => InitializeComponent();
}
