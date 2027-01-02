namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// The kind of word that colors with a certain text in their name stand for.
/// </summary>
/// <param name="Part">The text.</param>
/// <param name="Kind">The name of the kind. Null for code that isn't a word of its own.</param>
internal sealed record WordKind(string Part, string? Kind);
