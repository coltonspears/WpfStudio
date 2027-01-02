namespace WpfStudio.Extensions.Host.Theming;

/// <summary>
/// Finds the colour of WpfStudio's theme that fits one of Visual Studio's. Visual Studio has hundreds, whose names say where they
/// are used, so the parts of a name decide.
/// </summary>
internal static class ThemeNames
{
    private static readonly string[] Foregrounds = ["Text", "Glyph", "Chevron", "Arrow", "SelectionDots", "Watermark"];
    private static readonly string[] Edges = ["Border", "Line", "Separator", "Outline", "Shadow", "DragHandle", "Grip", "Thumb", "FocusVisual"];
    private static readonly string[] Windows = ["Environment", "CommandBar", "CommandShelf", "MainWindow", "StartPage", "DocWell", "TitleBar", "Caption"];
    private static readonly string[] Inputs = ["ComboBox", "DropDown", "SearchBox", "SearchControl", "TextBox", "CheckBox", "ControlEdit", "FileTabSelected", "TreeBackground", "WindowKey"];
    private static readonly string[] Raised = ["Button", "Menu", "Popup", "ToolTip", "Info", "Card", "Smart"];

    /// <summary>
    /// Finds the name of the fitting colour.
    /// </summary>
    /// <param name="name">Visual Studio's name for a colour.</param>
    /// <returns>WpfStudio's name.</returns>
    public static string Of(string name)
    {
        if (Has(name, "Link") || Has(name, "Hyperlink") || Has(name, "Squiggles"))
        {
            return "Accent";
        }

        if (Foregrounds.Any(part => Has(name, part)) && !Has(name, "TextBox") && !Has(name, "Background"))
        {
            return ForegroundOf(name);
        }

        if (Edges.Any(part => Has(name, part)))
        {
            return Has(name, "Focused") || Has(name, "FocusVisual") || Has(name, "Accent") ? "Accent" : "Border";
        }

        return SurfaceOf(name);
    }

    private static string ForegroundOf(string name)
    {
        if (Has(name, "Disabled") || Has(name, "Gray"))
        {
            return "Subtle";
        }

        return Has(name, "Inactive") || Has(name, "Hint") || Has(name, "Watermark") || Has(name, "Unfocused") ? "Muted" : "Text";
    }

    private static string SurfaceOf(string name)
    {
        if (Has(name, "MouseDown") || Has(name, "Pressed"))
        {
            return "Pressed";
        }

        if (Has(name, "MouseOver") || Has(name, "Hover") || Has(name, "Hot") || Has(name, "DragOver"))
        {
            return "Hover";
        }

        if (Has(name, "Accent") || Has(name, "IndicatorFill"))
        {
            return "AccentFill";
        }

        if (Has(name, "SelectedItem") || Has(name, "Highlight") || name.EndsWith("Selection", StringComparison.Ordinal) || name.EndsWith("Selected", StringComparison.Ordinal))
        {
            return Has(name, "Inactive") ? "InactiveSelection" : "Selection";
        }

        if (Inputs.Any(part => Has(name, part)))
        {
            return "Editor";
        }

        if (Raised.Any(part => Has(name, part)))
        {
            return "Raised";
        }

        return Windows.Any(part => Has(name, part)) ? "Window" : "Surface";
    }

    private static bool Has(string name, string part) => name.Contains(part, StringComparison.Ordinal);
}
