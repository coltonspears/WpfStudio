using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// How the word "sky" looks.
/// </summary>
[Export(typeof(EditorFormatDefinition))]
[ClassificationType(ClassificationTypeNames = BlueWords.Name)]
[Name(BlueWords.Name)]
[UserVisible(true)]
[Order(After = Priority.High)]
internal sealed class BlueFormat : ClassificationFormatDefinition
{
    /// <summary>
    /// Sets the color.
    /// </summary>
    public BlueFormat()
    {
        DisplayName = "Sky";
        ForegroundColor = Colors.DodgerBlue;
        IsBold = true;
    }
}
