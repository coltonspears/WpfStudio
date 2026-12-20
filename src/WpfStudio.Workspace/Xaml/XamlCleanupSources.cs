namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// What C# says that XAML cleanup must respect: every identifier and every string literal, and the words inside the literals.
/// A key, name or file name that C# mentions in any of these ways counts as used. That is deliberately loose: a key looked up by
/// <c>FindResource("Accent")</c>, a name read by <c>GetTemplateChild("PART_Track")</c> and a dictionary loaded from
/// <c>"/Themes/Dark.xaml"</c> must never be reported, and telling those apart from a mere mention would take far more than this.
/// Comments are skipped, so a key named in a comment is not protected by it.
/// </summary>
internal sealed class XamlCleanupSources
{
    private readonly HashSet<string> _identifiers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _literals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string> _fileWords = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads each text in parallel and merges what they mention.</summary>
    public static XamlCleanupSources Read(IReadOnlyList<string> texts, CancellationToken token)
    {
        var parts = new XamlCleanupSources[texts.Count];
        Parallel.For(0, texts.Count, new ParallelOptions { CancellationToken = token }, i =>
        {
            var part = new XamlCleanupSources();
            part.Scan(texts[i], token);
            parts[i] = part;
        });
        var result = new XamlCleanupSources();
        foreach (var part in parts)
        {
            result._identifiers.UnionWith(part._identifiers);
            result._literals.UnionWith(part._literals);
            result._words.UnionWith(part._words);
            result._fileWords.UnionWith(part._fileWords);
        }
        return result;
    }

    /// <summary>A resource key C# could look up or add: a whole literal, a word in one, or an identifier, since <c>nameof(Accent)</c>
    /// and a constant of that name reach the key without spelling it in a string.</summary>
    public bool MentionsKey(string key) => _literals.Contains(key) || _words.Contains(key) || _identifiers.Contains(key);
    /// <summary>A name C# could use: the generated field by identifier, or the element by a string.</summary>
    public bool MentionsName(string name) => _identifiers.Contains(name) || _words.Contains(name);
    /// <summary>A file name, such as "Dark.xaml", in any literal path, compared without case as URIs are.</summary>
    public bool MentionsFile(string fileName) => _fileWords.Contains(fileName);

    private void Scan(string text, CancellationToken token)
    {
        int i = 0;
        while (i < text.Length)
        {
            if ((i & 0xFFF) == 0) token.ThrowIfCancellationRequested();
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i = LineEnd(text, i);
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                i = CharEnd(text, i);
                continue;
            }
            if (c is '"' or '$' or '@' && StringStart(text, i) is { } literal)
            {
                i = ReadString(text, literal.Start, literal.Verbatim);
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                _identifiers.Add(text[start..i]);
                continue;
            }
            i++;
        }
    }

    /// <summary>Where a string literal's opening quote is, and whether backslashes are literal, when one starts at <paramref name="i"/>.</summary>
    private static (int Start, bool Verbatim)? StringStart(string text, int i)
    {
        bool verbatim = false;
        int at = i;
        // $"", @"", $@"", @$"" and $$"""..."""
        while (at < text.Length && text[at] is '$' or '@')
        {
            verbatim |= text[at] == '@';
            at++;
        }
        if (at >= text.Length || text[at] != '"') return null;
        return (at, verbatim);
    }

    private int ReadString(string text, int quote, bool verbatim)
    {
        // Raw literals: three or more quotes, closed by the same number.
        int quotes = 0;
        while (quote + quotes < text.Length && text[quote + quotes] == '"') quotes++;
        if (quotes >= 3)
        {
            var fence = new string('"', quotes);
            int close = text.IndexOf(fence, quote + quotes, StringComparison.Ordinal);
            int end = close < 0 ? text.Length : close;
            AddLiteral(text[(quote + quotes)..end]);
            return close < 0 ? text.Length : close + quotes;
        }
        if (quotes == 2)
        {
            AddLiteral("");
            return quote + 2;
        }
        var value = new System.Text.StringBuilder();
        int i = quote + 1;
        while (i < text.Length)
        {
            char c = text[i];
            if (verbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        value.Append('"');
                        i += 2;
                        continue;
                    }
                    i++;
                    break;
                }
            }
            else
            {
                if (c == '\\' && i + 1 < text.Length)
                {
                    value.Append(Escape(text[i + 1]));
                    i += 2;
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    break;
                }
                if (c is '\r' or '\n') break;
            }
            value.Append(c);
            i++;
        }
        AddLiteral(value.ToString());
        return i;
    }

    private static char Escape(char c) => c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => c };

    private void AddLiteral(string literal)
    {
        if (literal.Length == 0 || literal.Length > 4096) return;
        _literals.Add(literal);
        int start = -1;
        for (int i = 0; i <= literal.Length; i++)
        {
            bool word = i < literal.Length && (char.IsLetterOrDigit(literal[i]) || literal[i] is '_' or '.' or '-');
            if (word)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start < 0) continue;
            AddWord(literal[start..i]);
            start = -1;
        }
    }

    private void AddWord(string word)
    {
        _words.Add(word);
        _fileWords.Add(word);
        // "Brushes.Accent" and "Accent-Hover" also name "Accent" and "Hover".
        if (word.IndexOfAny(['.', '-']) < 0) return;
        foreach (var part in word.Split(['.', '-'], StringSplitOptions.RemoveEmptyEntries)) _words.Add(part);
    }

    private static int LineEnd(string text, int i)
    {
        int end = text.IndexOf('\n', i);
        return end < 0 ? text.Length : end + 1;
    }

    private static int CharEnd(string text, int i)
    {
        // 'a', '\'', '\u0041'; a stray apostrophe must not swallow the file.
        for (int at = i + 1; at < text.Length && at < i + 12; at++)
        {
            if (text[at] == '\\')
            {
                at++;
                continue;
            }
            if (text[at] == '\'') return at + 1;
            if (text[at] is '\r' or '\n') return at;
        }
        return i + 1;
    }
}
