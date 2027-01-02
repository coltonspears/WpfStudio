using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Formatting;

namespace WpfStudio.Extensions.Host.Editing.ToolTips;

/// <summary>
/// A text in the colors of the editor.
/// </summary>
internal sealed class ClassifiedText : TextBlock
{
    private readonly IClassificationFormatMap _looks;
    private readonly IClassificationTypeRegistryService _types;

    /// <summary>
    /// Draws the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="looks">The looks of the editor.</param>
    /// <param name="types">The kinds of text.</param>
    public ClassifiedText(ClassifiedTextElement text, IClassificationFormatMap looks, IClassificationTypeRegistryService types)
    {
        _looks = looks;
        _types = types;
        TextWrapping = TextWrapping.Wrap;
        foreach (var run in text.Runs)
        {
            Inlines.Add(Draw(run));
        }
    }

    private Inline Draw(ClassifiedTextRun run)
    {
        Inline inline = new Run(run.Text);
        if (run.NavigationAction is { } navigate)
        {
            var link = new Hyperlink(inline);
            link.Click += (_, _) => navigate();
            inline = link;
        }

        if (_types.GetClassificationType(run.ClassificationTypeName) is { } type)
        {
            Paint(inline, _looks.GetTextProperties(type));
        }

        if (run.Style.HasFlag(ClassifiedTextRunStyle.Bold))
        {
            inline.FontWeight = FontWeights.Bold;
        }

        if (run.Style.HasFlag(ClassifiedTextRunStyle.Italic))
        {
            inline.FontStyle = FontStyles.Italic;
        }

        if (run.Style.HasFlag(ClassifiedTextRunStyle.Underline))
        {
            inline.TextDecorations = System.Windows.TextDecorations.Underline;
        }

        if (run.Tooltip is { Length: > 0 } tip)
        {
            inline.ToolTip = tip;
        }

        return inline;
    }

    private static void Paint(Inline inline, TextFormattingRunProperties look)
    {
        if (!look.ForegroundBrushEmpty)
        {
            inline.Foreground = look.ForegroundBrush;
        }

        if (!look.BoldEmpty && look.Bold)
        {
            inline.FontWeight = FontWeights.Bold;
        }

        if (!look.ItalicEmpty && look.Italic)
        {
            inline.FontStyle = FontStyles.Italic;
        }
    }
}
