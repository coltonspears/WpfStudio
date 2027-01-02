using System.Text;

namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// Turns a text with places to fill in into what it is without them. Servers are told not to send such texts, but some do.
/// </summary>
internal static class SnippetText
{
    /// <summary>
    /// Leaves out the places and keeps their examples: "max(${1:a}, $2)" becomes "max(a, )".
    /// </summary>
    /// <param name="snippet">The text.</param>
    public static string Flatten(string snippet)
    {
        var text = new StringBuilder(snippet.Length);
        var open = 0;
        for (var at = 0; at < snippet.Length; at++)
        {
            switch (snippet[at])
            {
                case '\\' when at + 1 < snippet.Length && snippet[at + 1] is '$' or '}' or '\\':
                    text.Append(snippet[++at]);
                    break;
                case '$' when ChoicesAt(snippet, at) is { } choices:
                    text.Append(choices.Split(',')[0]);
                    at = snippet.IndexOf("|}", at, StringComparison.Ordinal) + 1;
                    break;
                case '$' when at + 1 < snippet.Length && snippet[at + 1] == '{':
                    at = SkipName(snippet, at + 2);
                    open++;
                    break;
                case '$' when at + 1 < snippet.Length && IsName(snippet[at + 1]):
                    at = SkipWord(snippet, at + 1) - 1;
                    break;
                case '}' when open > 0:
                    open--;
                    break;
                default:
                    text.Append(snippet[at]);
                    break;
            }
        }

        return text.ToString();
    }

    // "${1|one,two|}" has several examples, of which the first is as good as any.
    private static string? ChoicesAt(string snippet, int at)
    {
        if (!snippet.AsSpan(at).StartsWith("${"))
        {
            return null;
        }

        var start = SkipWord(snippet, at + 2);
        var end = snippet.IndexOf("|}", at, StringComparison.Ordinal);

        return start < end && snippet[start] == '|' ? snippet[(start + 1)..end] : null;
    }

    // Stops at the colon before the example, or right before the closing brace.
    private static int SkipName(string snippet, int at)
    {
        var end = SkipWord(snippet, at);

        return end < snippet.Length && snippet[end] == ':' ? end : end - 1;
    }

    private static int SkipWord(string snippet, int at)
    {
        while (at < snippet.Length && IsName(snippet[at]))
        {
            at++;
        }

        return at;
    }

    private static bool IsName(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';
}
