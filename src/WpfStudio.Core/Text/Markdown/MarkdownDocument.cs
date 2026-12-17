using System.Text;

namespace WpfStudio.Core.Text.Markdown;

/// <summary>
/// A parsed Markdown file: its top-level blocks in order, each with the source text it came from. The preview keeps the
/// rendering of a block whose source did not change, and scrolls by the line each block starts on.
/// </summary>
public sealed record MarkdownDocument(IReadOnlyList<MarkdownBlock> Blocks, IReadOnlyList<string> Sources)
{
    public static MarkdownDocument Empty { get; } = new([], []);

    /// <summary>The text of inline content without its formatting, as a heading's anchor or an image's alt text uses it.</summary>
    public static string PlainText(IEnumerable<MarkdownInline> content)
    {
        var text = new StringBuilder();
        Append(text, content);
        return text.ToString();

        static void Append(StringBuilder text, IEnumerable<MarkdownInline> content)
        {
            foreach (var inline in content)
                switch (inline)
                {
                    case MarkdownText plain: text.Append(plain.Text); break;
                    case MarkdownCode code: text.Append(code.Code); break;
                    case MarkdownLineBreak: text.Append(' '); break;
                    case MarkdownImage image: text.Append(image.Alt); break;
                    case MarkdownSpan span: Append(text, span.Content); break;
                    case MarkdownLink link: Append(text, link.Content); break;
                }
        }
    }
}

/// <summary>How a table column aligns its cells, from the colons of the delimiter row.</summary>
public enum MarkdownAlignment { None, Left, Center, Right }

/// <summary>A block, with the 1-based source line it starts on.</summary>
public abstract record MarkdownBlock(int Line);

/// <summary>A heading, level 1 to 6, with the anchor a <c>#fragment</c> link names it by (GitHub's rule: lower case, dashes).</summary>
public sealed record MarkdownHeading(int Line, int Level, IReadOnlyList<MarkdownInline> Content, string Anchor) : MarkdownBlock(Line);

public sealed record MarkdownParagraph(int Line, IReadOnlyList<MarkdownInline> Content) : MarkdownBlock(Line);

/// <summary>A fenced or indented code block; <see cref="Language"/> is the first word of the fence's info string, or empty.</summary>
public sealed record MarkdownCodeBlock(int Line, string Language, string Code) : MarkdownBlock(Line);

/// <summary>Raw HTML. It is shown as the text it is, never interpreted.</summary>
public sealed record MarkdownHtmlBlock(int Line, string Text) : MarkdownBlock(Line);

public sealed record MarkdownQuote(int Line, IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock(Line);

public sealed record MarkdownList(int Line, bool IsOrdered, int Start, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock(Line);

/// <summary>A list item; <see cref="IsChecked"/> is set for a task list item (<c>- [ ]</c>, <c>- [x]</c>).</summary>
public sealed record MarkdownListItem(int Line, bool? IsChecked, IReadOnlyList<MarkdownBlock> Blocks);

public sealed record MarkdownRule(int Line) : MarkdownBlock(Line);

/// <summary>A GitHub pipe table. Every row has as many cells as the header.</summary>
public sealed record MarkdownTable(int Line, IReadOnlyList<MarkdownAlignment> Alignments, IReadOnlyList<IReadOnlyList<MarkdownInline>> Header,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows) : MarkdownBlock(Line);

public abstract record MarkdownInline;

public sealed record MarkdownText(string Text) : MarkdownInline;

public sealed record MarkdownCode(string Code) : MarkdownInline;

public enum MarkdownSpanKind { Emphasis, Strong, Strikethrough }

/// <summary>Emphasis, strong emphasis or strikethrough around other inline content.</summary>
public sealed record MarkdownSpan(MarkdownSpanKind Kind, IReadOnlyList<MarkdownInline> Content) : MarkdownInline;

public sealed record MarkdownLink(string Url, string Title, IReadOnlyList<MarkdownInline> Content) : MarkdownInline;

public sealed record MarkdownImage(string Url, string Title, string Alt) : MarkdownInline;

/// <summary>A hard line break (two spaces or a backslash at the end of a line). A soft break is a space in the text.</summary>
public sealed record MarkdownLineBreak : MarkdownInline;
