using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Projection;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// What a view needs of the other parts.
/// </summary>
[Export]
internal sealed class ViewParts
{
    /// <summary>
    /// Maps positions between buffers.
    /// </summary>
    [Import]
    public required IBufferGraphFactoryService Graphs { get; init; }

    /// <summary>
    /// The options of views and buffers.
    /// </summary>
    [Import]
    public required IEditorOptionsFactoryService Options { get; init; }

    /// <summary>
    /// Makes the model of several carets.
    /// </summary>
    [Import]
    public required IMultiSelectionBrokerFactory Selections { get; init; }

    /// <summary>
    /// Collects the tags of a view.
    /// </summary>
    [Import]
    public required IViewTagAggregatorFactoryService Tags { get; init; }

    /// <summary>
    /// The looks of classifications.
    /// </summary>
    [Import]
    public required IClassificationFormatMapService Classifications { get; init; }

    /// <summary>
    /// The looks of everything else.
    /// </summary>
    [Import]
    public required IEditorFormatMapService Formats { get; init; }

    /// <summary>
    /// The kinds of text.
    /// </summary>
    [Import]
    public required IContentTypeRegistryService Kinds { get; init; }

    /// <summary>
    /// Calls the code of extensions in such a way that a failure of theirs stays theirs.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }

    /// <summary>
    /// The layers on which extensions draw.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<AdornmentLayerDefinition, IOrderable>> Layers { get; init; }

    /// <summary>
    /// The groups of popups that keep out of each other's way.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<SpaceReservationManagerDefinition, IOrderable>> Popups { get; init; }
}
