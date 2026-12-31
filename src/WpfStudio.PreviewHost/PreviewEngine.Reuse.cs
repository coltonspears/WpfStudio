using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

// An edit that only moves text, such as a line break, an indentation or a comment, does not change the view. The live preview then
// keeps the view it has and answers with the same picture and outline, at the positions they have in the edited text.
public sealed partial class PreviewEngine
{
    /// <summary>What the view that is loaded now answers without a render. Null once something other than its text could have changed it.</summary>
    private RenderedView? _rendered;

    /// <param name="Request">The last request this view answered.</param>
    /// <param name="Snapshot">The answer.</param>
    /// <param name="StartedUtc">When its render began. A file written later is not in the view.</param>
    /// <param name="Loaded">What the text said that WPF read, once an edit was compared with it.</param>
    /// <param name="Current">The same for the text of <paramref name="Request"/>.</param>
    private sealed record RenderedView(PreviewRequest Request, PreviewSnapshot Snapshot, DateTime StartedUtc,
        XamlContent? Loaded = null, XamlContent? Current = null);

    private void RememberRendered(PreviewRequest request, PreviewSnapshot snapshot, DateTime startedUtc)
    {
        if (snapshot.Success && request is { Mode: PreviewMode.Source, Scenario: null } && _scene.Document is not null)
            _rendered = new(request, snapshot, startedUtc);
    }

    /// <summary>The answer to <paramref name="request"/> from the view that is already loaded, or null when it has to be rendered.</summary>
    private PreviewSnapshot? AnswerFromRendered(PreviewRequest request)
    {
        if (!request.ReuseUnchanged || _rendered is not { } rendered || _scene.Document is not { } document || _scene.Root is null
            || !AsksForTheSame(rendered.Request, request)) return null;
        var before = rendered.Current ?? XamlContent.Read(rendered.Request.Text);
        if (before is null || XamlContent.Read(request.Text) is not { } after || !after.SaysTheSameAs(before)
            || PreviewSourceFiles.AnyWrittenSince(rendered.StartedUtc, request, after)) return null;

        var loaded = rendered.Loaded ?? before;
        var moves = new XamlMoves(request, before, after);
        document.Move(request, moves, XamlMoves.Pair(loaded, after));
        _log.Move(moves);
        _layout.Clear();
        _scene.Version = request.Version;
        _native.Initialize();
        var snapshot = rendered.Snapshot with
        {
            Version = request.Version,
            Surface = _native.Identity,
            Nodes = rendered.Snapshot.Nodes.Select(moves.Move).ToArray(),
            Diagnostics = rendered.Snapshot.Diagnostics.Select(moves.Move).ToArray(),
            DesignData = rendered.Snapshot.DesignData?.Select(moves.Move).ToArray()
        };
        _rendered = new(request, snapshot, rendered.StartedUtc, loaded, after);
        return snapshot;
    }

    /// <summary>Whether two requests differ in nothing but the text. A list is compared by what it holds, since each request brings its own.</summary>
    private static bool AsksForTheSame(PreviewRequest previous, PreviewRequest next)
    {
        static PreviewRequest WithoutText(PreviewRequest request) => request with
        {
            Text = "",
            Version = 0,
            ReuseUnchanged = false,
            // The editor asks for another picture when it needs a larger one than it has.
            PictureScale = 1,
            References = null,
            SymbolDirectories = null,
            Sample = null
        };
        return WithoutText(previous) == WithoutText(next)
            && SameItems(previous.References?.Assemblies, next.References?.Assemblies)
            && SameItems(previous.References?.SearchDirectories, next.References?.SearchDirectories)
            && SameItems(previous.References?.Warnings, next.References?.Warnings)
            && SameItems(previous.SymbolDirectories, next.SymbolDirectories)
            && SameSample(previous.Sample, next.Sample);
    }

    private static bool SameSample(PreviewSampleSettings? previous, PreviewSampleSettings? next)
    {
        if (previous is null || next is null) return previous is null && next is null;
        return previous with { Values = null } == next with { Values = null }
            && SameItems(previous.Values?.Select(value => value.Member).ToArray(), next.Values?.Select(value => value.Member).ToArray())
            && (previous.Values ?? []).Zip(next.Values ?? [], (one, other) => SameItems(one.Values, other.Values)).All(same => same);
    }

    private static bool SameItems<T>(IReadOnlyList<T>? previous, IReadOnlyList<T>? next) =>
        previous is null || next is null ? previous is null && next is null : previous.SequenceEqual(next);
}
