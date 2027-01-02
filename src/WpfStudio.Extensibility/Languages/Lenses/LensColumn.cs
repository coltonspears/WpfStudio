namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// A column of the table about a declaration.
/// </summary>
/// <param name="Title">What it says at the top.</param>
/// <param name="Width">How wide it is. Up to 1, it is that share of the room that the others leave.</param>
public sealed record LensColumn(string Title, double Width);
