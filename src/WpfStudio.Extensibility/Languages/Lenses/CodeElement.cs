namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// A declaration in a file.
/// </summary>
/// <param name="Start">Where it starts.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Description">Its name after those of the types around it, such as "Shape.Area".</param>
/// <param name="Kind">What it declares.</param>
public sealed record CodeElement(int Start, int Length, string Description, CodeElementKind Kind);
