namespace WpfStudio.App.Features.Testing;

/// <summary>
/// The coverage view of the Tests pane. DataContext is <see cref="Coverage.CoverageViewModel"/>. It is in the Tests pane's namespace so that
/// the pane names it with the prefix it already has.
/// </summary>
public partial class CoveragePane
{
    public CoveragePane() => InitializeComponent();
}
