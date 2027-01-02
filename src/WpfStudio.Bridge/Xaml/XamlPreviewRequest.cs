namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// What to draw.
/// </summary>
/// <param name="path">The XAML file.</param>
public sealed class XamlPreviewRequest(string path)
{
    /// <summary>
    /// The XAML file.
    /// </summary>
    public string Path { get; } = path;

    /// <summary>
    /// How much room it gets across, in units of 1/96 inch. Null for the size that it asks for itself.
    /// </summary>
    public double? Width { get; set; }

    /// <summary>
    /// How much room it gets down. Null for the size that it asks for itself.
    /// </summary>
    public double? Height { get; set; }

    /// <summary>
    /// The name of one of the sample scenes that the project declares for it. Null for none.
    /// </summary>
    public string? Scenario { get; set; }
}
