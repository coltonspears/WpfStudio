using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// The parts of a text that extensions let the user fold.
/// </summary>
internal sealed class GuestRegions : IDisposable
{
    private readonly EditorView _view;
    private readonly IIdeDocument _file;
    private readonly IMessenger _messenger;
    private readonly ITagAggregator<IOutliningRegionTag> _regions;
    private readonly ITagAggregator<IStructureTag> _structure;

    /// <summary>
    /// Watches the text.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="file">The file in it.</param>
    /// <param name="services">What it takes.</param>
    public GuestRegions(EditorView view, IIdeDocument file, RegionServices services)
    {
        _view = view;
        _file = file;
        _messenger = services.Messenger;
        _regions = services.Tags.CreateTagAggregator<IOutliningRegionTag>(view);
        _structure = services.Tags.CreateTagAggregator<IStructureTag>(view);
        _regions.BatchedTagsChanged += OnTagsChanged;
        _structure.BatchedTagsChanged += OnTagsChanged;
        view.Properties[typeof(GuestRegions)] = this;
        if (Find().Count > 0)
        {
            Tell();
        }
    }

    /// <summary>
    /// The parts that can be folded.
    /// </summary>
    public IReadOnlyList<CodeRegion> Find()
    {
        var snapshot = _view.TextSnapshot;
        var whole = new SnapshotSpan(snapshot, 0, snapshot.Length);

        return
        [
            .. _regions.GetTags(whole).SelectMany(tag => Translate(tag, snapshot)),
            .. _structure
                .GetTags(whole)
                .Select(tag => tag.Tag)
                .Where(tag => tag is { IsCollapsible: true, OutliningSpan: not null })
                .Select(Translate)
        ];
    }

    /// <summary>
    /// The mark of an extension for a part.
    /// </summary>
    /// <param name="span">The part.</param>
    /// <returns>Null when it is a part that WpfStudio knows itself.</returns>
    public IOutliningRegionTag? MarkOf(SnapshotSpan span) => _regions.GetTags(span)
        .FirstOrDefault(tag => tag.Span.GetSpans(span.Snapshot).Contains(span))?
        .Tag;

    /// <inheritdoc/>
    public void Dispose()
    {
        _regions.BatchedTagsChanged -= OnTagsChanged;
        _structure.BatchedTagsChanged -= OnTagsChanged;
        _regions.Dispose();
        _structure.Dispose();
    }

    private static IEnumerable<CodeRegion> Translate(IMappingTagSpan<IOutliningRegionTag> tag, ITextSnapshot snapshot) =>
        tag.Span
            .GetSpans(snapshot)
            .Take(1)
            .Select(span => At(span, tag.Tag.CollapsedForm) with { IsFoldedAtStart = tag.Tag.IsDefaultCollapsed });

    private CodeRegion Translate(IStructureTag tag)
    {
        var span = new SnapshotSpan(tag.Snapshot, tag.OutliningSpan ?? default).TranslateTo(_view.TextSnapshot, SpanTrackingMode.EdgeExclusive);

        return At(span, tag.GetCollapsedForm()) with { IsFoldedAtStart = tag.IsDefaultCollapsed };
    }

    private static CodeRegion At(SnapshotSpan span, object? title) => new(span.Start.Position, span.End.Position, title as string ?? "");

    private void OnTagsChanged(object? sender, BatchedTagsChangedEventArgs e) => Tell();

    private void Tell() => _messenger.Send(new RegionsChangedMessage(_file.Path));
}
