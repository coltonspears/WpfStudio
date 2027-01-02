using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Operations;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// The options of parts that WpfStudio's editor doesn't have, such as the map beside the scroll bar. Without a definition, an
/// extension that only wants to turn such a part off would fail.
/// </summary>
internal static class PlainOptions
{
    /// <summary>
    /// All of them.
    /// </summary>
    public static IReadOnlyList<EditorOptionDefinition> All { get; } =
    [
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowScrollBarAnnotationsOptionId, false),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowEnhancedScrollBarOptionId, false),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowChangeTrackingMarginOptionId, false),
        new PlainOption<double>(DefaultTextViewHostOptions.ChangeTrackingMarginWidthOptionId, 0),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowPreviewOptionId, false),
        new PlainOption<int>(DefaultTextViewHostOptions.PreviewSizeOptionId, 0),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowCaretPositionOptionId, false),
        new PlainOption<bool>(DefaultTextViewHostOptions.SourceImageMarginEnabledOptionId, false),
        new PlainOption<double>(DefaultTextViewHostOptions.SourceImageMarginWidthOptionId, 0),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowMarksOptionId, false),
        new PlainOption<bool>(DefaultTextViewHostOptions.ShowErrorsOptionId, false),
        new PlainOption<double>(DefaultTextViewHostOptions.MarkMarginWidthOptionId, 0),
        new PlainOption<double>(DefaultTextViewHostOptions.ErrorMarginWidthOptionId, 0),
        new PlainOption<bool>(ExpandContractSelectionOptions.ExpandContractSelectionEnabledKey, false)
    ];
}
