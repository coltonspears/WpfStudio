using Microsoft.VisualStudio.Text.Editor;

namespace Microsoft.VisualStudio.Text.Classification;

/// <summary>
/// Finds the looks that an editor uses.
/// </summary>
public interface IClassificationFormatMapService
{
    /// <summary>
    /// The looks of an editor.
    /// </summary>
    IClassificationFormatMap GetClassificationFormatMap(ITextView textView);

    /// <summary>
    /// The looks of a group of editors, such as "text".
    /// </summary>
    IClassificationFormatMap GetClassificationFormatMap(string category);
}
