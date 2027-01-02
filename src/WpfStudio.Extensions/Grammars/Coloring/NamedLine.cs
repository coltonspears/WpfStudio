namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// A line whose parts have names.
/// </summary>
/// <param name="Spans">The parts, in order, without gaps.</param>
/// <param name="End">What goes on in the next line.</param>
public sealed record NamedLine(IReadOnlyList<ScopeSpan> Spans, LineState End);
