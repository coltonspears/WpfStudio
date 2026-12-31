using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.PreviewHost;

// The view stays as it is while its text is edited without a change to what it says. Only the positions follow the text.
internal sealed partial class PreviewDocument
{
    /// <summary>From where WPF read something to where it is now. WPF keeps the positions it read the view with. Null until something moved.</summary>
    private Dictionary<(int Line, int Column), (int Line, int Column)>? _movedSinceLoad;

    /// <param name="request">The request that carries the text as it is now.</param>
    /// <param name="moves">From the positions this document has to those of the text as it is now.</param>
    /// <param name="movedSinceLoad">The same from the text WPF read, which can be several edits back.</param>
    public void Move(PreviewRequest request, XamlMoves moves, Dictionary<(int Line, int Column), (int Line, int Column)> movedSinceLoad)
    {
        InitializeLayoutSources(request);
        if (RootSource is { } root) RootSource = moves.Move(root);
        foreach (string id in _sources.Keys.ToArray()) _sources[id] = moves.Move(_sources[id]);
        foreach (string id in _layoutSources.Keys.ToArray())
        {
            var source = _layoutSources[id];
            _layoutSources[id] = source with
            {
                Element = moves.Move(source.Element),
                Parent = source.Parent is { } parent ? moves.Move(parent) : null
            };
        }
        for (int index = 0; index < Diagnostics.Count; index++) Diagnostics[index] = moves.Move(Diagnostics[index]);
        for (int index = 0; index < DesignData.Count; index++) DesignData[index] = moves.Move(DesignData[index]);
        _movedSinceLoad = movedSinceLoad;
    }

    /// <summary>A position WPF reports for something it loaded, as a position in the text as it is now. One in another document stays as it is.</summary>
    public InspectionSourceHint? CurrentPosition(InspectionSourceHint? loaded) =>
        loaded is not null && _movedSinceLoad is { } moved && _bindingDocumentUri is { } document
            && Uri.TryCreate(loaded.Uri, UriKind.Absolute, out var uri) && uri == document
            && moved.TryGetValue((loaded.Line, loaded.Column), out var position)
            ? loaded with { Line = position.Line, Column = position.Column }
            : loaded;
}
