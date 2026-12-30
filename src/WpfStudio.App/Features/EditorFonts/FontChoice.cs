namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// One font of the editor's font list.
/// </summary>
/// <param name="Name">The name the setting holds and WPF finds the font by.</param>
/// <param name="Width">Whether its characters line up in columns.</param>
/// <param name="Weights">The OpenType weights it can be drawn in, lightest first; none when the font is not installed.</param>
public sealed record FontChoice(string Name, FontWidth Width, IReadOnlyList<int> Weights)
{
    /// <summary>
    /// The heading the list shows the font under.
    /// </summary>
    public string Group => Width switch
    {
        FontWidth.Fixed        => "FIXED WIDTH",
        FontWidth.Proportional => "OTHER FONTS",
        _                      => "FROM YOUR SETTINGS",
    };

    /// <summary>
    /// Two choices of one name are the same choice. A saved font is offered before anything is known about it, and has to stay
    /// selected once the installed fonts are read.
    /// </summary>
    public bool Equals(FontChoice? other) => string.Equals(Name, other?.Name, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

    /// <inheritdoc/>
    public override string ToString() => Name;
}
