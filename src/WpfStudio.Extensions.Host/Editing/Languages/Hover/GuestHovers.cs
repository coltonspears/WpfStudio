using System.ComponentModel.Composition;
using System.Windows;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.ToolTips;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// What extensions say about the text under the pointer.
/// </summary>
[Export]
internal sealed class GuestHovers
{
    /// <summary>
    /// Asks the extensions.
    /// </summary>
    [Import]
    public required IAsyncQuickInfoBroker Broker { get; init; }

    /// <summary>
    /// Draws what they say.
    /// </summary>
    [Import]
    public required ElementViews Elements { get; init; }

    /// <summary>
    /// Finds the underlined errors.
    /// </summary>
    [Import]
    public required IViewTagAggregatorFactoryService Tags { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }

    /// <summary>
    /// Finds what they say, beginning with the errors.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="offset">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public async Task<IReadOnlyList<object>> DescribeAsync(EditorView view, int offset, CancellationToken cancellationToken = default)
    {
        List<object> found = [.. Draw(view, FaultsAt(view, view.PointAt(offset)))];
        var place = view.TextSnapshot.CreateTrackingPoint(Math.Min(offset, view.TextSnapshot.Length), PointTrackingMode.Negative);
        var info = await Guard.CallExtensionPointAsync(Broker, () => Broker.GetQuickInfoItemsAsync(view, place, cancellationToken), null);
        if (info is not null)
        {
            found.AddRange(Draw(view, info.Items));
        }

        return found;
    }

    private IEnumerable<object> FaultsAt(EditorView view, SnapshotPoint point)
    {
        var tags = view.Properties.GetOrCreateSingletonProperty(() => Watch(view));

        return tags.GetTags(new SnapshotSpan(point, point))
            .Select(tag => tag.Tag.ToolTipContent)
            .Where(content => content is not null)
            .Distinct();
    }

    private ITagAggregator<IErrorTag> Watch(EditorView view)
    {
        var tags = Tags.CreateTagAggregator<IErrorTag>(view);
        view.Closed += (_, _) => tags.Dispose();

        return tags;
    }

    private IEnumerable<object> Draw(EditorView view, IEnumerable<object> contents) => contents
        .Select(content => content is string ? content : Elements.CreateViewElement<UIElement>(view, content))
        .OfType<object>();
}
