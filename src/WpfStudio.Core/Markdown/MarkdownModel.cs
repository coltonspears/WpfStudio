namespace WpfStudio.Core.Markdown;

/// <summary>A piece of a Markdown document. <paramref name="Line"/> is the one-based source line it starts on.</summary>
public abstract record MarkdownBlock(int Line);

/// <param name="Anchor">What a link to this heading names after "#", unique in the document.</param>
public sealed record MarkdownHeading(int Level, IReadOnlyList<MarkdownInline> Content, string Anchor, int Line) : MarkdownBlock(Line);
public sealed record MarkdownParagraph(IReadOnlyList<MarkdownInline> Content, int Line) : MarkdownBlock(Line);
/// <param name="Text">The code as it is in the file, which is what to copy.</param>
/// <param name="Language">The first word after the opening fence, or empty.</param>
public sealed record MarkdownCode(string Text, string Language, int Line) : MarkdownBlock(Line)
{
    /// <summary>The code with spaces for its tabs, which is what to show: text on a page has tab stops of its own, and they do not line up.</summary>
    public string Display => Text.Contains('\t', StringComparison.Ordinal) ? string.Join('\n', Text.Split('\n').Select(MarkdownParser.ExpandTabs)) : Text;
}
/// <param name="Alert">GitHub's kind of highlighted quote ("note", "tip", "important", "warning", "caution"), or empty for a plain one.</param>
public sealed record MarkdownQuote(string Alert, IReadOnlyList<MarkdownBlock> Children, int Line) : MarkdownBlock(Line);
/// <param name="IsLoose">The items were written with blank lines between them, so they are set apart.</param>
public sealed record MarkdownList(bool IsOrdered, int Start, bool IsLoose, IReadOnlyList<MarkdownListItem> Items, int Line) : MarkdownBlock(Line);
/// <param name="IsChecked">Whether a task is done; null for an item that is no task.</param>
public sealed record MarkdownListItem(bool? IsChecked, IReadOnlyList<MarkdownBlock> Children, int Line);
/// <param name="Rows">Every row with as many cells as there are columns.</param>
public sealed record MarkdownTable(IReadOnlyList<MarkdownAlignment> Columns, IReadOnlyList<IReadOnlyList<MarkdownInline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows, int Line) : MarkdownBlock(Line);
public sealed record MarkdownRule(int Line) : MarkdownBlock(Line);

public enum MarkdownAlignment { None, Left, Center, Right }

/// <summary>A piece of running text.</summary>
public abstract record MarkdownInline;
public sealed record MarkdownText(string Text) : MarkdownInline;
public sealed record MarkdownCodeSpan(string Text) : MarkdownInline;
public sealed record MarkdownEmphasis(MarkdownStyle Style, IReadOnlyList<MarkdownInline> Content) : MarkdownInline;
public sealed record MarkdownLink(string Target, string Title, IReadOnlyList<MarkdownInline> Content) : MarkdownInline;
/// <param name="Width">How wide an HTML tag asks for it to be, or null for its own width.</param>
public sealed record MarkdownImage(string Source, string Title, string Description, double? Width = null) : MarkdownInline;
public sealed record MarkdownLineBreak : MarkdownInline;

public enum MarkdownStyle { Italic, Bold, Strikethrough }

/// <summary>A parsed Markdown document.</summary>
/// <param name="Blocks">The top-level blocks in order.</param>
/// <param name="Keys">
/// Each top-level block's own source text. Two blocks with the same key look the same as long as <paramref name="References"/>
/// is the same too, which lets a preview keep what it has already drawn.
/// </param>
/// <param name="References">Every link definition in the document, as one text to compare.</param>
public sealed record MarkdownDocument(IReadOnlyList<MarkdownBlock> Blocks, IReadOnlyList<string> Keys, string References)
{
    public static MarkdownDocument Empty { get; } = new([], [], "");
    public static MarkdownDocument Parse(string text, CancellationToken cancel = default) => MarkdownParser.Parse(text, cancel);

    /// <summary>
    /// The start of the document, up to about <paramref name="pieces"/> paragraphs, cells and runs of text: what can be drawn
    /// without keeping anyone waiting. The same document when it is no larger.
    /// </summary>
    public MarkdownDocument Take(int pieces)
    {
        for (var index = 0; index < Blocks.Count; index++)
        {
            var weight = Weight(Blocks[index]);
            if (weight <= pieces)
            {
                pieces -= weight;
                continue;
            }
            // A long table or list is shown as far as it goes; anything else that large is left out whole.
            var part = Shorten(Blocks[index], pieces);
            return part is null ? new([.. Blocks.Take(index)], [.. Keys.Take(index)], References) : new([.. Blocks.Take(index), part], [.. Keys.Take(index), Keys[index] + "\0" + pieces], References);
        }
        return this;
    }

    private static MarkdownBlock? Shorten(MarkdownBlock block, int pieces)
    {
        switch (block)
        {
            case MarkdownTable table when table.Rows.TakeWhile(row => (pieces -= row.Sum(Weight) + row.Count) > 0).ToArray() is { Length: > 0 } rows:
                return table with { Rows = rows };
            case MarkdownList list when list.Items.TakeWhile(item => (pieces -= 1 + item.Children.Sum(Weight)) > 0).ToArray() is { Length: > 0 } items:
                return list with { Items = items };
            default:
                return null;
        }
    }

    private static int Weight(MarkdownBlock block) => 1 + block switch
    {
        MarkdownHeading heading => Weight(heading.Content),
        MarkdownParagraph paragraph => Weight(paragraph.Content),
        // Code is coloured, so that each line becomes several pieces.
        MarkdownCode code => 4 * code.Text.AsSpan().Count('\n'),
        MarkdownQuote quote => quote.Children.Sum(Weight),
        MarkdownList list => list.Items.Sum(item => 1 + item.Children.Sum(Weight)),
        MarkdownTable table => table.Header.Sum(Weight) + table.Rows.Sum(row => row.Count + row.Sum(Weight)),
        _ => 0
    };

    private static int Weight(IReadOnlyList<MarkdownInline> content) => content.Sum(inline => 1 + inline switch { MarkdownEmphasis emphasis => Weight(emphasis.Content), MarkdownLink link => Weight(link.Content), _ => 0 });

    /// <summary>The text of inlines without their formatting, as for a heading's anchor or an image's description.</summary>
    public static string PlainText(IEnumerable<MarkdownInline> content) => string.Concat(content.Select(inline => inline switch
    {
        MarkdownText text => text.Text,
        MarkdownCodeSpan code => code.Text,
        MarkdownEmphasis emphasis => PlainText(emphasis.Content),
        MarkdownLink link => PlainText(link.Content),
        MarkdownImage image => image.Description,
        MarkdownLineBreak => " ",
        _ => ""
    }));
}
