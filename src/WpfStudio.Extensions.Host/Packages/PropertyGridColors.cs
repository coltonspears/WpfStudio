using System.Windows.Forms;
using Microsoft.VisualStudio.PlatformUI;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Gives the property grid on a settings page the colours of the window.
/// </summary>
internal static class PropertyGridColors
{
    /// <summary>
    /// Colours a grid.
    /// </summary>
    /// <param name="grid">The grid.</param>
    /// <returns>The same grid.</returns>
    public static PropertyGrid Apply(PropertyGrid grid)
    {
        var background = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey);
        var text = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowTextColorKey);
        var line = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBorderColorKey);
        grid.BackColor = background;
        grid.ViewBackColor = background;
        grid.ViewForeColor = text;
        grid.ViewBorderColor = line;
        grid.LineColor = line;
        grid.CategoryForeColor = text;
        grid.CategorySplitterColor = line;
        grid.HelpBackColor = background;
        grid.HelpForeColor = text;
        grid.HelpBorderColor = line;

        return grid;
    }
}
