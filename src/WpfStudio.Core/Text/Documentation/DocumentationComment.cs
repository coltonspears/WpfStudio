namespace WpfStudio.Core.Text;

/// <summary>
/// The lines of one <c>///</c> comment.
/// </summary>
/// <param name="Start">Where the slashes of its first line begin.</param>
/// <param name="End">Where the text of its last line ends.</param>
public readonly record struct DocumentationComment(int Start, int End);
