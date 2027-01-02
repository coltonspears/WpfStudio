using System;
using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Text.Formatting;

namespace Microsoft.VisualStudio.Text.Classification;

/// <summary>
/// Says what each kind of text looks like.
/// </summary>
public interface IClassificationFormatMap
{
    /// <summary>
    /// The kinds of text, the most important last.
    /// </summary>
    ReadOnlyCollection<IClassificationType> CurrentPriorityOrder { get; }

    /// <summary>
    /// The look of text of no kind.
    /// </summary>
    TextFormattingRunProperties DefaultTextProperties { get; set; }

    /// <summary>
    /// Several changes are being made.
    /// </summary>
    bool IsInBatchUpdate { get; }

    /// <summary>
    /// The look of something has changed.
    /// </summary>
    event EventHandler<EventArgs> ClassificationFormatMappingChanged;

    /// <summary>
    /// The look of a kind of text, with what it takes over from others.
    /// </summary>
    TextFormattingRunProperties GetTextProperties(IClassificationType classificationType);

    /// <summary>
    /// The look of a kind of text, as it was set for it.
    /// </summary>
    TextFormattingRunProperties GetExplicitTextProperties(IClassificationType classificationType);

    /// <summary>
    /// The name under which the look is kept.
    /// </summary>
    string GetEditorFormatMapKey(IClassificationType classificationType);

    /// <summary>
    /// Gives a kind of text a look.
    /// </summary>
    void AddExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties);

    /// <summary>
    /// Gives a kind of text a look and a place in the order.
    /// </summary>
    void AddExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties, IClassificationType priority);

    /// <summary>
    /// Changes the look of a kind of text.
    /// </summary>
    void SetTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties);

    /// <summary>
    /// Changes what is set for a kind of text.
    /// </summary>
    void SetExplicitTextProperties(IClassificationType classificationType, TextFormattingRunProperties properties);

    /// <summary>
    /// Swaps two kinds of text in the order.
    /// </summary>
    void SwapPriorities(IClassificationType firstType, IClassificationType secondType);

    /// <summary>
    /// Begins several changes.
    /// </summary>
    void BeginBatchUpdate();

    /// <summary>
    /// Ends several changes.
    /// </summary>
    void EndBatchUpdate();
}
