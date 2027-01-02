namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// A part of a line and what kind of word it is.
/// </summary>
/// <param name="Start">Where it begins in the line.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Kind">The name of the kind, such as "comment".</param>
internal sealed record CodeWord(int Start, int Length, string Kind);
