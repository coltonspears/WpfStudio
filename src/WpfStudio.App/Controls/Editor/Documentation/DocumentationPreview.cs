using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Shows a documentation comment to be read: its words without slashes and tags.
/// </summary>
internal static class DocumentationPreview
{
    private const double Gap = 6;

    /// <summary>
    /// Builds the preview of <paramref name="comment"/>, with <paramref name="hint"/>, what a click does, below it.
    /// </summary>
    public static FrameworkElement Create(string comment, string hint)
    {
        var panel = new StackPanel { MaxWidth = 560 };

        foreach (var part in DocumentationText.Read(comment))
        {
            panel.Children.Add(BlockOf(part));
        }

        var footer = new TextBlock
        {
            Text = hint,
            FontSize = 11,
        };

        footer.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(footer);

        return panel;
    }

    private static TextBlock BlockOf(DocumentationPart part)
    {
        var block = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, Gap),
            TextWrapping = TextWrapping.Wrap,
        };

        if (part.Label.Length > 0)
        {
            block.Inlines.Add(new Run(part.Label + "  ") { FontWeight = FontWeights.SemiBold });
        }

        block.Inlines.Add(new Run(part.Text));

        return block;
    }
}
