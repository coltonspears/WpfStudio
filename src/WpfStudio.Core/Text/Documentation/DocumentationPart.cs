namespace WpfStudio.Core.Text;

/// <summary>
/// One paragraph of a documentation comment as it is read rather than written.
/// </summary>
/// <param name="Label">What it is about, such as a parameter's name or "Returns"; empty for the summary.</param>
/// <param name="Text">Its words without tags. A line break separates paragraphs.</param>
public sealed record DocumentationPart(string Label, string Text);
