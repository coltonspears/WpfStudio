using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text;

/// <summary>
/// Finds what belongs to a documentation comment: the declaration it is about, and the place to start editing it.
/// </summary>
public static partial class DocumentationComments
{
    /// <summary>
    /// Where the declaration below <paramref name="comment"/> begins, past its attributes and any directives. Null when nothing follows
    /// that the comment could be about.
    /// </summary>
    public static int? DeclarationOf(string text, DocumentationComment comment)
    {
        var index = comment.End;

        while (true)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index == text.Length || text[index] == '}')
            {
                return null;
            }

            if (text[index] == '#' || IsLineComment(text, index))
            {
                index = CSharpFolding.LineEnd(text, index);
                continue;
            }

            if (text[index] != '[')
            {
                return index;
            }

            index = AttributeEnd(text, index);
        }
    }

    /// <summary>
    /// Where the words of <paramref name="comment"/> begin, past the tags that open it. A comment of nothing but tags gives the end of its first line.
    /// </summary>
    public static int WordsOf(string text, DocumentationComment comment)
    {
        var words = Words().Match(text, comment.Start, comment.End - comment.Start);

        return words.Success
            ? words.Groups["words"].Index
            : Math.Min(FirstLineEnd(text, comment), comment.End);
    }

    private static int FirstLineEnd(string text, DocumentationComment comment)
    {
        var end = CSharpFolding.LineEnd(text, comment.Start);

        return end > comment.Start && text[end - 1] == '\r' ? end - 1 : end;
    }

    private static bool IsLineComment(string text, int index) =>
        text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/';

    private static int AttributeEnd(string text, int open)
    {
        var depth = 0;

        for (var index = open; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '[':
                    depth++;
                    break;

                case ']' when --depth == 0:
                    return index + 1;

                case '"' or '\'':
                    index = LiteralEnd(text, index) - 1;
                    break;
            }
        }

        return text.Length;
    }

    private static int LiteralEnd(string text, int quote) =>
        text[quote] == '"' && text[quote - 1] == '@'
            ? CSharpFolding.SkipVerbatim(text, quote)
            : CSharpFolding.SkipLiteral(text, quote);

    [GeneratedRegex(@"^[ \t]*///[ \t]*(<[^>\r\n]*>[ \t]*)*(?<words>[^\s<])", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
