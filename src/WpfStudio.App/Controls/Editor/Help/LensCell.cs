namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// A text in the table about a declaration.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Width">The width of its column.</param>
public sealed record LensCell(string Text, double Width);
