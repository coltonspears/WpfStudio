namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// A part of a line and its names.
/// </summary>
/// <param name="Start">Where it begins in the line.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Scopes">Its names. Null when it has none.</param>
public sealed record ScopeSpan(int Start, int Length, ScopePath? Scopes);
