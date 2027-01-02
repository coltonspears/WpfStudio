namespace WpfStudio.Extensibility.Languages.Regions;

/// <summary>
/// A part of a text that can be folded.
/// </summary>
/// <param name="Start">Where it begins.</param>
/// <param name="End">Where it ends.</param>
/// <param name="Title">What stands there while it is folded.</param>
public sealed record CodeRegion(int Start, int End, string Title)
{
    /// <summary>
    /// Whether it is folded when it shows for the first time.
    /// </summary>
    public bool IsFoldedAtStart { get; init; }
}
