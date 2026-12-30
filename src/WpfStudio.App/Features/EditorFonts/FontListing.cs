namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// The installed fonts as they were read.
/// </summary>
/// <param name="Choices">What a font list offers, fixed-width fonts first.</param>
/// <param name="ByName">Every name an installed font goes by, those of single faces such as "Cascadia Mono Light" among them.</param>
internal sealed record FontListing(IReadOnlyList<FontChoice> Choices, IReadOnlyDictionary<string, FontChoice> ByName)
{
    /// <summary>
    /// What stands in until the fonts are read, and when they cannot be.
    /// </summary>
    public static FontListing Empty { get; } = new([], new Dictionary<string, FontChoice>());
}
