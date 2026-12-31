using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

/// <summary>Where everything in a XAML text is after an edit that changed only how the text is written.</summary>
internal sealed class XamlMoves
{
    private readonly PreviewRequest _request;
    private readonly int[] _lineStarts;
    private readonly Dictionary<(int Line, int Column), (int Line, int Column)> _positions;
    private readonly Dictionary<SourceLocation, SourceLocation> _sources = [];

    /// <param name="request">The request that carries the text as it is now.</param>
    /// <param name="before">The text the positions to be moved are in.</param>
    /// <param name="after">The text as it is now, which says the same.</param>
    public XamlMoves(PreviewRequest request, XamlContent before, XamlContent after)
    {
        _request = request;
        _lineStarts = PreviewDocument.LineStarts(request.Text);
        _positions = Pair(before, after);
    }

    /// <summary>Each position in one text with the position of the same element or attribute in the other.</summary>
    public static Dictionary<(int Line, int Column), (int Line, int Column)> Pair(XamlContent before, XamlContent after)
    {
        var positions = new Dictionary<(int Line, int Column), (int Line, int Column)>(before.Positions.Count);
        for (int index = 0; index < before.Positions.Count; index++) positions[before.Positions[index]] = after.Positions[index];
        return positions;
    }

    /// <summary>Moves the start tag of an element. Its length changes as well when the edit was inside the tag.</summary>
    public SourceLocation Move(SourceLocation source)
    {
        if (_sources.TryGetValue(source, out var known)) return known;
        // A location starts at the element's bracket, one column before the name.
        var moved = _positions.TryGetValue((source.Line, source.Column + 1), out var position)
            ? PreviewDocument.StartTag(_request, _lineStarts, position.Line, position.Column, source.DisplayText)
            : source;
        return _sources[source] = moved;
    }

    public PreviewNode Move(PreviewNode node) => node.Source is { } source ? node with { Source = Move(source) } : node;

    public PreviewDiagnostic Move(PreviewDiagnostic diagnostic) =>
        diagnostic is { Line: { } line, Column: { } column } && _positions.TryGetValue((line, column), out var position)
            ? diagnostic with { Line = position.Line, Column = position.Column }
            : diagnostic;

    public PreviewDesignData Move(PreviewDesignData data) =>
        data is { Line: { } line, Column: { } column } && _positions.TryGetValue((line, column), out var position)
            ? data with { Line = position.Line, Column = position.Column }
            : data;
}
