using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ICSharpCode.AvalonEdit;
using WpfStudio.Core.Markdown;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// Draws the small Markdown texts that language servers write about code. Pictures and tables are left out, and links can't be followed,
/// because the card goes away with the pointer.
/// </summary>
internal static class MarkdownBlocks
{
    private const double Gap = 6;
    private const double Indent = 16;

    /// <summary>
    /// Draws a text.
    /// </summary>
    /// <param name="source">The text in Markdown.</param>
    /// <param name="editor">The editor, whose font code is written in.</param>
    public static UIElement Draw(string source, TextEditor editor) => StackOf(MarkdownDocument.Parse(source).Blocks, editor);

    private static StackPanel StackOf(IReadOnlyList<MarkdownBlock> blocks, TextEditor editor)
    {
        var stack = new StackPanel();
        foreach (var element in blocks.Select(block => ElementOf(block, editor)).OfType<FrameworkElement>())
        {
            if (stack.Children.Count > 0)
            {
                element.Margin = new Thickness(element.Margin.Left, Gap, 0, 0);
            }

            stack.Children.Add(element);
        }

        return stack;
    }

    private static FrameworkElement? ElementOf(MarkdownBlock block, TextEditor editor) => block switch
    {
        MarkdownHeading heading     => HeadingOf(heading, editor),
        MarkdownParagraph paragraph => TextOf(paragraph.Content, editor),
        MarkdownCode code           => CodeOf(code.Text.TrimEnd(), editor),
        MarkdownQuote quote         => QuoteOf(quote, editor),
        MarkdownList list           => ListOf(list, editor),
        MarkdownRule                => new Border { Height = 1 }.WithResource(Border.BackgroundProperty, "BorderBrush"),
        _                           => null
    };

    private static TextBlock HeadingOf(MarkdownHeading heading, TextEditor editor)
    {
        var text = TextOf(heading.Content, editor);
        text.FontWeight = FontWeights.SemiBold;

        return text;
    }

    private static TextBlock TextOf(IReadOnlyList<MarkdownInline> content, TextEditor editor)
    {
        var text = new TextBlock
        {
            FontSize = HelpContent.TextSizeOf(editor),
            TextWrapping = TextWrapping.Wrap
        }.WithResource(TextBlock.ForegroundProperty, "TextBrush");
        text.Inlines.AddRange(InlinesOf(content, editor));

        return text;
    }

    private static TextBlock CodeOf(string code, TextEditor editor) =>
        new TextBlock
        {
            Text = code,
            FontFamily = editor.FontFamily,
            FontSize = HelpContent.TextSizeOf(editor),
            TextWrapping = TextWrapping.Wrap
        }.WithResource(TextBlock.ForegroundProperty, "TextBrush");

    private static StackPanel QuoteOf(MarkdownQuote quote, TextEditor editor)
    {
        var stack = StackOf(quote.Children, editor);
        stack.Margin = new Thickness(Indent, 0, 0, 0);

        return stack;
    }

    private static StackPanel ListOf(MarkdownList list, TextEditor editor)
    {
        var stack = new StackPanel();
        var number = list.Start;
        foreach (var item in list.Items)
        {
            var row = new DockPanel();
            var mark = TextOf([new MarkdownText(list.IsOrdered ? $"{number}." : "•")], editor);
            mark.MinWidth = Indent;
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(StackOf(item.Children, editor));
            stack.Children.Add(row);
            number++;
        }

        return stack;
    }

    private static IEnumerable<Inline> InlinesOf(IReadOnlyList<MarkdownInline> content, TextEditor editor) =>
        content.Select(part => InlineOf(part, editor)).OfType<Inline>();

    private static Inline? InlineOf(MarkdownInline part, TextEditor editor) => part switch
    {
        MarkdownText text         => new Run(text.Text),
        MarkdownCodeSpan code     => CodeRun(code.Text, editor),
        MarkdownEmphasis emphasis => EmphasisOf(emphasis, editor),
        MarkdownLink link         => SpanOf(link.Content, editor),
        MarkdownLineBreak         => new LineBreak(),
        _                         => null
    };

    private static Run CodeRun(string code, TextEditor editor)
    {
        var run = new Run(code)
        {
            FontFamily = editor.FontFamily
        };
        run.SetResourceReference(TextElement.BackgroundProperty, "InlayHintBackgroundBrush");

        return run;
    }

    private static Span EmphasisOf(MarkdownEmphasis emphasis, TextEditor editor)
    {
        var span = SpanOf(emphasis.Content, editor);
        switch (emphasis.Style)
        {
            case MarkdownStyle.Bold:
                span.FontWeight = FontWeights.SemiBold;
                break;
            case MarkdownStyle.Italic:
                span.FontStyle = FontStyles.Italic;
                break;
            case MarkdownStyle.Strikethrough:
                span.TextDecorations = TextDecorations.Strikethrough;
                break;
        }

        return span;
    }

    private static Span SpanOf(IReadOnlyList<MarkdownInline> content, TextEditor editor)
    {
        var span = new Span();
        span.Inlines.AddRange(InlinesOf(content, editor));

        return span;
    }
}
