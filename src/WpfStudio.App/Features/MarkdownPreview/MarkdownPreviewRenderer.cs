using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using WpfStudio.Core.Text.Markdown;
using MdList = WpfStudio.Core.Text.Markdown.MarkdownList;

namespace WpfStudio.App.Features.MarkdownPreview;

/// <summary>
/// Builds WPF flow-document blocks from a parsed Markdown document. Colours are theme resources, so a theme switch
/// recolours the preview without rendering it again. Pictures and links are handed to the callbacks.
/// </summary>
internal sealed class MarkdownPreviewRenderer(FontFamily codeFont, double codeFontSize, Action<string> openLink, Func<string, Image?> createImage)
{
    public Block Render(MarkdownBlock block) => block switch
    {
        MarkdownHeading heading => RenderHeading(heading),
        MarkdownParagraph paragraph => RenderParagraph(paragraph.Content),
        MarkdownCodeBlock code => RenderCode(code),
        MarkdownHtmlBlock html => RenderHtml(html),
        MarkdownQuote quote => RenderQuote(quote),
        MdList list => RenderList(list),
        MarkdownRule => RenderRule(),
        MarkdownTable table => RenderTable(table),
        _ => new Paragraph(),
    };

    private static readonly double[] HeadingSizes = [26, 21, 17.5, 15.5, 14, 13];

    private Paragraph RenderHeading(MarkdownHeading heading)
    {
        var paragraph = new Paragraph { FontSize = HeadingSizes[Math.Clamp(heading.Level, 1, 6) - 1], FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, heading.Level <= 2 ? 18 : 14, 0, 8) };
        if (heading.Level <= 2)
        {
            paragraph.BorderThickness = new Thickness(0, 0, 0, 1);
            paragraph.Padding = new Thickness(0, 0, 0, 5);
            paragraph.SetResourceReference(Block.BorderBrushProperty, "BorderBrush");
        }
        if (heading.Level == 6) paragraph.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        AddInlines(paragraph.Inlines, heading.Content);
        return paragraph;
    }

    private Paragraph RenderParagraph(IReadOnlyList<MarkdownInline> content)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
        AddInlines(paragraph.Inlines, content);
        return paragraph;
    }

    private Section RenderCode(MarkdownCodeBlock code)
    {
        var section = new Section { Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(1) };
        section.SetResourceReference(TextElement.BackgroundProperty, "RaisedBrush");
        section.SetResourceReference(Block.BorderBrushProperty, "BorderBrush");
        if (code.Language.Length > 0)
        {
            var label = new Paragraph(new Run(code.Language)) { FontSize = 11, Margin = new Thickness(0, 0, 0, 4), TextAlignment = TextAlignment.Right };
            label.SetResourceReference(TextElement.ForegroundProperty, "SubtleBrush");
            section.Blocks.Add(label);
        }
        var text = new Paragraph { FontFamily = codeFont, FontSize = codeFontSize, Margin = new Thickness(0) };
        AddLines(text.Inlines, code.Code);
        section.Blocks.Add(text);
        return section;
    }

    /// <summary>Raw HTML is shown as the text it is: never interpreted, so a README cannot run or fetch anything.</summary>
    private Paragraph RenderHtml(MarkdownHtmlBlock html)
    {
        var paragraph = new Paragraph { FontFamily = codeFont, FontSize = codeFontSize, Margin = new Thickness(0, 0, 0, 10) };
        paragraph.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        AddLines(paragraph.Inlines, html.Text);
        return paragraph;
    }

    private Section RenderQuote(MarkdownQuote quote)
    {
        var section = new Section { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Margin = new Thickness(0, 0, 0, 10) };
        section.SetResourceReference(Block.BorderBrushProperty, "StrongBorderBrush");
        section.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        foreach (var block in quote.Blocks) section.Blocks.Add(Render(block));
        return section;
    }

    private List RenderList(MdList list)
    {
        var isTaskList = list.Items.Any(item => item.IsChecked is not null);
        var result = new List
        {
            MarkerStyle = isTaskList ? TextMarkerStyle.None : list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            StartIndex = Math.Max(1, list.Start),
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(isTaskList ? 4 : 24, 0, 0, 0),
        };
        foreach (var item in list.Items)
        {
            var listItem = new ListItem();
            foreach (var block in item.Blocks)
            {
                var rendered = Render(block);
                // Items read as one list, not as separate paragraphs.
                rendered.Margin = new Thickness(0, 0, 0, 3);
                listItem.Blocks.Add(rendered);
            }
            if (item.IsChecked is { } isChecked)
            {
                if (listItem.Blocks.FirstBlock is not Paragraph first)
                {
                    first = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                    if (listItem.Blocks.FirstBlock is { } existing) listItem.Blocks.InsertBefore(existing, first);
                    else listItem.Blocks.Add(first);
                }
                var box = new CheckBox { IsChecked = isChecked, IsHitTestVisible = false, Focusable = false, IsTabStop = false, Margin = new Thickness(0, 0, 6, -3), VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(box, isChecked ? "Done" : "Not done");
                var container = new InlineUIContainer(box) { BaselineAlignment = BaselineAlignment.Center };
                if (first.Inlines.FirstInline is { } firstInline) first.Inlines.InsertBefore(firstInline, container);
                else first.Inlines.Add(container);
            }
            result.ListItems.Add(listItem);
        }
        return result;
    }

    private static Paragraph RenderRule()
    {
        var rule = new Paragraph { BorderThickness = new Thickness(0, 2, 0, 0), Margin = new Thickness(0, 6, 0, 14), FontSize = 1, LineHeight = 1 };
        rule.SetResourceReference(Block.BorderBrushProperty, "BorderBrush");
        return rule;
    }

    private Table RenderTable(MarkdownTable table)
    {
        var result = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(1, 1, 0, 0) };
        result.SetResourceReference(Block.BorderBrushProperty, "BorderBrush");
        foreach (var _ in table.Alignments) result.Columns.Add(new TableColumn { Width = GridLength.Auto });
        var header = new TableRowGroup { FontWeight = FontWeights.SemiBold };
        header.SetResourceReference(TextElement.BackgroundProperty, "RaisedBrush");
        header.Rows.Add(RenderRow(table.Header, table.Alignments));
        result.RowGroups.Add(header);
        var body = new TableRowGroup();
        foreach (var row in table.Rows) body.Rows.Add(RenderRow(row, table.Alignments));
        result.RowGroups.Add(body);
        return result;
    }

    private TableRow RenderRow(IReadOnlyList<IReadOnlyList<MarkdownInline>> cells, IReadOnlyList<MarkdownAlignment> alignments)
    {
        var row = new TableRow();
        for (var column = 0; column < alignments.Count; column++)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0), TextAlignment = alignments[column] switch { MarkdownAlignment.Center => TextAlignment.Center, MarkdownAlignment.Right => TextAlignment.Right, _ => TextAlignment.Left } };
            if (column < cells.Count) AddInlines(paragraph.Inlines, cells[column]);
            var cell = new TableCell(paragraph) { Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 1, 1) };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "BorderBrush");
            row.Cells.Add(cell);
        }
        return row;
    }

    // ------------------------------------------------------------------ Inlines

    private void AddInlines(InlineCollection target, IReadOnlyList<MarkdownInline> content)
    {
        foreach (var inline in content) target.Add(RenderInline(inline));
    }

    private Inline RenderInline(MarkdownInline inline)
    {
        switch (inline)
        {
            case MarkdownText text: return new Run(text.Text);
            case MarkdownCode code:
                {
                    var run = new Run(code.Code) { FontFamily = codeFont, FontSize = codeFontSize };
                    run.SetResourceReference(TextElement.BackgroundProperty, "RaisedBrush");
                    return run;
                }
            case MarkdownSpan span:
                {
                    Span result = span.Kind switch
                    {
                        MarkdownSpanKind.Strong => new Bold(),
                        MarkdownSpanKind.Emphasis => new Italic(),
                        _ => new Span { TextDecorations = TextDecorations.Strikethrough },
                    };
                    AddInlines(result.Inlines, span.Content);
                    return result;
                }
            case MarkdownLink link:
                {
                    var hyperlink = new Hyperlink { ToolTip = link.Title.Length > 0 ? link.Title + "\n" + link.Url : link.Url, Cursor = System.Windows.Input.Cursors.Hand };
                    hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
                    AddInlines(hyperlink.Inlines, link.Content);
                    var url = link.Url;
                    hyperlink.Click += (_, _) => openLink(url);
                    return hyperlink;
                }
            case MarkdownImage image:
                {
                    if (createImage(image.Url) is { } picture)
                    {
                        picture.ToolTip = image.Title.Length > 0 ? image.Title : image.Alt.Length > 0 ? image.Alt : null;
                        System.Windows.Automation.AutomationProperties.SetName(picture, image.Alt);
                        return new InlineUIContainer(picture) { BaselineAlignment = BaselineAlignment.Bottom };
                    }
                    // Pictures on the web are not fetched: the preview sends nothing anywhere. The alt text stands in.
                    var alt = new Run("[" + (image.Alt.Length > 0 ? image.Alt : "picture") + "]") { ToolTip = image.Url };
                    alt.SetResourceReference(TextElement.ForegroundProperty, "SubtleBrush");
                    return alt;
                }
            case MarkdownLineBreak: return new LineBreak();
            default: return new Run();
        }
    }

    /// <summary>Text with line breaks as separate runs, so code keeps its lines.</summary>
    private static void AddLines(InlineCollection target, string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) target.Add(new LineBreak());
            if (lines[i].Length > 0) target.Add(new Run(lines[i]));
        }
    }
}

/// <summary>The width a picture in the preview may take: the viewer's, less its page padding.</summary>
internal sealed class MarkdownPreviewWidthConverter : IValueConverter
{
    public static MarkdownPreviewWidthConverter Instance { get; } = new();
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value is double width && width > 80 ? width - 64 : double.PositiveInfinity;
    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}
