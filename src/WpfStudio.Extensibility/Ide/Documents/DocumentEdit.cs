namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// A change of a document's text.
/// </summary>
/// <param name="Start">Where the change begins.</param>
/// <param name="Length">How much text goes.</param>
/// <param name="Text">What comes in its place.</param>
public sealed record DocumentEdit(int Start, int Length, string Text);
