using System.Runtime.CompilerServices;
using ICSharpCode.AvalonEdit.Folding;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Outlining;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// What can be folded in an editor, as extensions know it: the parts that WpfStudio finds itself and those of extensions.
/// </summary>
internal sealed class Outline : IOutliningManager
{
    private readonly EditorView _view;
    private readonly ConditionalWeakTable<FoldingSection, FoldedPart> _parts = [];
    private Dictionary<FoldingSection, bool> _seen = [];

    /// <summary>
    /// Watches an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public Outline(EditorView view)
    {
        _view = view;
        _seen = Look();
        view.LayoutChanged += OnLayoutChanged;
        view.Closed += (_, _) => Dispose();
    }

    /// <inheritdoc/>
    public event EventHandler<RegionsChangedEventArgs>? RegionsChanged;

    /// <inheritdoc/>
    public event EventHandler<RegionsExpandedEventArgs>? RegionsExpanded;

    /// <inheritdoc/>
    public event EventHandler<RegionsCollapsedEventArgs>? RegionsCollapsed;

    /// <inheritdoc/>
    public event EventHandler<OutliningEnabledEventArgs> OutliningEnabledChanged
    {
        add
        {
            // The user switches folding on and off for all files. Extensions have no say in it.
        }

        remove
        {
        }
    }

    /// <inheritdoc/>
    public bool Enabled
    {
        get => Manager is not null;
        set
        {
            // The same.
        }
    }

    private FoldingManager? Manager => _view.Area.TextView.GetService(typeof(FoldingManager)) as FoldingManager;

    private IEnumerable<FoldingSection> Sections => Manager?.AllFoldings ?? [];

    /// <summary>
    /// The parts inside another.
    /// </summary>
    /// <param name="section">The other.</param>
    public IEnumerable<FoldedPart> Inside(FoldingSection section) => Sections
        .Where(inner => !ReferenceEquals(inner, section) && inner.StartOffset >= section.StartOffset && inner.EndOffset <= section.EndOffset)
        .Select(PartOf);

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> GetCollapsedRegions(SnapshotSpan span) => GetCollapsedRegions(span, exposedRegionsOnly: false);

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> GetCollapsedRegions(SnapshotSpan span, bool exposedRegionsOnly) =>
        GetCollapsedRegions(new NormalizedSnapshotSpanCollection(span), exposedRegionsOnly);

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> GetCollapsedRegions(NormalizedSnapshotSpanCollection spans) => GetCollapsedRegions(spans, exposedRegionsOnly: false);

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> GetCollapsedRegions(NormalizedSnapshotSpanCollection spans, bool exposedRegionsOnly) => In(spans)
        .Where(section => section.IsFolded && (!exposedRegionsOnly || IsExposed(section)))
        .Select(PartOf)
        .ToList();

    /// <inheritdoc/>
    public IEnumerable<ICollapsible> GetAllRegions(SnapshotSpan span) => GetAllRegions(span, exposedRegionsOnly: false);

    /// <inheritdoc/>
    public IEnumerable<ICollapsible> GetAllRegions(SnapshotSpan span, bool exposedRegionsOnly) => GetAllRegions(new NormalizedSnapshotSpanCollection(span), exposedRegionsOnly);

    /// <inheritdoc/>
    public IEnumerable<ICollapsible> GetAllRegions(NormalizedSnapshotSpanCollection spans) => GetAllRegions(spans, exposedRegionsOnly: false);

    /// <inheritdoc/>
    public IEnumerable<ICollapsible> GetAllRegions(NormalizedSnapshotSpanCollection spans, bool exposedRegionsOnly) => In(spans)
        .Where(section => !exposedRegionsOnly || IsExposed(section))
        .Select(PartOf)
        .ToList();

    /// <inheritdoc/>
    public ICollapsible Expand(ICollapsed collapsible)
    {
        Fold([collapsible], isFolded: false);

        return collapsible;
    }

    /// <inheritdoc/>
    public ICollapsed? TryCollapse(ICollapsible collapsible)
    {
        Fold([collapsible], isFolded: true);

        return collapsible as FoldedPart;
    }

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> CollapseAll(SnapshotSpan span, Predicate<ICollapsible> match)
    {
        var parts = GetAllRegions(span).Where(part => !part.IsCollapsed && match(part)).ToList();
        Fold(parts, isFolded: true);

        return parts.OfType<ICollapsed>();
    }

    /// <inheritdoc/>
    public IEnumerable<ICollapsible> ExpandAll(SnapshotSpan span, Predicate<ICollapsed> match)
    {
        var parts = GetCollapsedRegions(span).Where(part => match(part)).ToList();
        Fold(parts, isFolded: false);

        return parts;
    }

    /// <inheritdoc/>
    public void Dispose() => _view.LayoutChanged -= OnLayoutChanged;

    private IEnumerable<FoldingSection> In(NormalizedSnapshotSpanCollection spans)
    {
        var places = spans.Select(span => span.TranslateTo(_view.TextSnapshot, SpanTrackingMode.EdgeInclusive)).ToList();

        return Sections.Where(section => places.Any(place => section.StartOffset < Math.Max(place.End.Position, place.Start.Position + 1) && section.EndOffset > place.Start.Position));
    }

    // Folded inside another folded part, it can't be seen.
    private bool IsExposed(FoldingSection section) => !Sections.Any(outer =>
        outer.IsFolded
        && !ReferenceEquals(outer, section)
        && outer.StartOffset <= section.StartOffset
        && outer.EndOffset >= section.EndOffset);

    private FoldedPart PartOf(FoldingSection section) => _parts.GetValue(section, Describe);

    private FoldedPart Describe(FoldingSection section)
    {
        var snapshot = _view.TextSnapshot;
        var span = new SnapshotSpan(snapshot, Span.FromBounds(Math.Min(section.StartOffset, snapshot.Length), Math.Min(section.EndOffset, snapshot.Length)));
        var mark = _view.Properties.TryGetProperty(typeof(GuestRegions), out GuestRegions regions) ? regions.MarkOf(span) : null;

        return new FoldedPart(section, snapshot.CreateTrackingSpan(span, SpanTrackingMode.EdgeExclusive), mark ?? new OutliningRegionTag(section.Title, span.GetText()), this);
    }

    private static void Fold(IEnumerable<ICollapsible> parts, bool isFolded)
    {
        foreach (var part in parts.OfType<FoldedPart>())
        {
            part.Section.IsFolded = isFolded;
        }
    }

    private Dictionary<FoldingSection, bool> Look() => Sections.ToDictionary(section => section, section => section.IsFolded);

    private void OnLayoutChanged(object? sender, TextViewLayoutChangedEventArgs e)
    {
        var (before, now) = (_seen, Look());
        _seen = now;
        if (now.Count != before.Count || now.Keys.Any(section => !before.ContainsKey(section)))
        {
            RegionsChanged?.Invoke(this, new RegionsChangedEventArgs(new SnapshotSpan(_view.TextSnapshot, 0, _view.TextSnapshot.Length)));
        }

        var folded = now
            .Where(pair => pair.Value && !before.GetValueOrDefault(pair.Key))
            .Select(pair => PartOf(pair.Key))
            .ToList();
        if (folded.Count > 0)
        {
            RegionsCollapsed?.Invoke(this, new RegionsCollapsedEventArgs(folded));
        }

        var opened = now
            .Where(pair => !pair.Value && before.GetValueOrDefault(pair.Key))
            .Select(pair => PartOf(pair.Key))
            .ToList();
        if (opened.Count > 0)
        {
            RegionsExpanded?.Invoke(this, new RegionsExpandedEventArgs(opened));
        }
    }
}
