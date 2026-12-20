namespace WpfStudio.Api.GraphQL;

public enum GraphQLTokenKind { Name, Punctuator, Int, Float, String, BlockString, Comment, Unknown, End }

/// <summary>One token of a GraphQL document: where it is and its text as written (strings with their quotes).</summary>
public readonly record struct GraphQLToken(GraphQLTokenKind Kind, int Start, int Length, string Text)
{
    public int End => Start + Length;
    public bool Is(string punctuator) => Kind == GraphQLTokenKind.Punctuator && Text == punctuator;
    public bool IsName(string name) => Kind == GraphQLTokenKind.Name && Text == name;
}

public enum GraphQLSeverity { Error, Warning }

/// <summary>Something wrong in a GraphQL document, at an offset into its text.</summary>
public sealed record GraphQLDiagnostic(string Message, int Start, int Length, GraphQLSeverity Severity = GraphQLSeverity.Error);

/// <summary>
/// Splits GraphQL text into tokens. Commas, white space and byte order marks are insignificant in GraphQL and are left
/// out; comments are kept only when asked for. It never throws: a character it does not know becomes an
/// <see cref="GraphQLTokenKind.Unknown"/> token, and an unterminated string runs to the end of its line.
/// </summary>
public static class GraphQLLexer
{
    public static List<GraphQLToken> Tokenize(string text, bool keepComments = false, List<GraphQLDiagnostic>? errors = null)
    {
        var tokens = new List<GraphQLToken>(Math.Min(text.Length / 3 + 4, 1 << 16));
        int i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is ' ' or '\t' or '\r' or '\n' or ',' or '\uFEFF')
            {
                i++;
                continue;
            }
            int start = i;
            if (c == '#')
            {
                while (i < text.Length && text[i] is not ('\r' or '\n')) i++;
                if (keepComments) tokens.Add(new(GraphQLTokenKind.Comment, start, i - start, text[start..i]));
                continue;
            }
            if (IsNameStart(c))
            {
                while (i < text.Length && IsNamePart(text[i])) i++;
                tokens.Add(new(GraphQLTokenKind.Name, start, i - start, text[start..i]));
                continue;
            }
            if (c == '.')
            {
                if (i + 2 < text.Length && text[i + 1] == '.' && text[i + 2] == '.')
                {
                    tokens.Add(new(GraphQLTokenKind.Punctuator, start, 3, "..."));
                    i += 3;
                    continue;
                }
                // Two dots while typing the third: one token, so the parser reports one problem.
                while (i < text.Length && text[i] == '.') i++;
                errors?.Add(new("Expected ... (three dots).", start, i - start));
                tokens.Add(new(GraphQLTokenKind.Unknown, start, i - start, text[start..i]));
                continue;
            }
            if (c is '!' or '$' or '&' or '(' or ')' or ':' or '=' or '@' or '[' or ']' or '{' or '|' or '}')
            {
                tokens.Add(new(GraphQLTokenKind.Punctuator, start, 1, c.ToString()));
                i++;
                continue;
            }
            if (c == '-' || char.IsAsciiDigit(c))
            {
                i = ReadNumber(text, i, out var isFloat);
                if (i == start + 1 && c == '-')
                {
                    errors?.Add(new("Expected a number after -.", start, 1));
                    tokens.Add(new(GraphQLTokenKind.Unknown, start, 1, "-"));
                    continue;
                }
                tokens.Add(new(isFloat ? GraphQLTokenKind.Float : GraphQLTokenKind.Int, start, i - start, text[start..i]));
                continue;
            }
            if (c == '"')
            {
                if (i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
                {
                    i += 3;
                    var closed = false;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\' && i + 3 < text.Length && text[i + 1] == '"' && text[i + 2] == '"' && text[i + 3] == '"')
                        {
                            i += 4;
                            continue;
                        }
                        if (text[i] == '"' && i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
                        {
                            i += 3;
                            closed = true;
                            break;
                        }
                        i++;
                    }
                    if (!closed) errors?.Add(new("This block string is not closed with \"\"\".", start, 3));
                    tokens.Add(new(GraphQLTokenKind.BlockString, start, i - start, text[start..i]));
                    continue;
                }
                i++;
                var ended = false;
                while (i < text.Length && text[i] is not ('\r' or '\n'))
                {
                    if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is not ('\r' or '\n'))
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i] == '"')
                    {
                        i++;
                        ended = true;
                        break;
                    }
                    i++;
                }
                if (!ended) errors?.Add(new("This string is not closed with \".", start, i - start));
                tokens.Add(new(GraphQLTokenKind.String, start, i - start, text[start..i]));
                continue;
            }
            errors?.Add(new($"'{c}' cannot appear here.", start, 1));
            tokens.Add(new(GraphQLTokenKind.Unknown, start, 1, c.ToString()));
            i++;
        }
        tokens.Add(new(GraphQLTokenKind.End, text.Length, 0, ""));
        return tokens;
    }

    public static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';
    public static bool IsNamePart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static int ReadNumber(string text, int i, out bool isFloat)
    {
        isFloat = false;
        if (text[i] == '-') i++;
        while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        if (i + 1 < text.Length && text[i] == '.' && char.IsAsciiDigit(text[i + 1]))
        {
            isFloat = true;
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        }
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            int at = i + 1;
            if (at < text.Length && text[at] is '+' or '-') at++;
            if (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                isFloat = true;
                i = at;
                while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
            }
        }
        return i;
    }

    /// <summary>The value of a string token: quotes removed, escapes read, and a block string's indentation taken off.</summary>
    public static string StringValue(GraphQLToken token)
    {
        var text = token.Text;
        if (token.Kind == GraphQLTokenKind.BlockString)
        {
            var inner = text.Length >= 6 && text.EndsWith("\"\"\"", StringComparison.Ordinal) ? text[3..^3] : text[3..];
            return BlockValue(inner.Replace("\\\"\"\"", "\"\"\"", StringComparison.Ordinal));
        }
        if (token.Kind != GraphQLTokenKind.String) return text;
        var body = text.Length >= 2 && text[^1] == '"' ? text[1..^1] : text[1..];
        if (!body.Contains('\\', StringComparison.Ordinal)) return body;
        var builder = new System.Text.StringBuilder(body.Length);
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] != '\\' || i + 1 >= body.Length)
            {
                builder.Append(body[i]);
                continue;
            }
            var next = body[++i];
            switch (next)
            {
                case 'n':
                    builder.Append('\n');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 'b':
                    builder.Append('\b');
                    break;
                case 'f':
                    builder.Append('\f');
                    break;
                case 'u' when i + 4 < body.Length && int.TryParse(body.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var code):
                    builder.Append((char)code);
                    i += 4;
                    break;
                default:
                    builder.Append(next);
                    break;
            }
        }
        return builder.ToString();
    }

    // The common indentation of every line but the first is removed, and blank first and last lines with it, as the specification says.
    private static string BlockValue(string raw)
    {
        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        int common = int.MaxValue;
        for (int i = 1; i < lines.Length; i++)
        {
            var indent = lines[i].Length - lines[i].TrimStart(' ', '\t').Length;
            if (indent < lines[i].Length) common = Math.Min(common, indent);
        }
        if (common != int.MaxValue)
            for (int i = 1; i < lines.Length; i++) lines[i] = lines[i].Length >= common ? lines[i][common..] : "";
        int first = 0, last = lines.Length - 1;
        while (first <= last && lines[first].Trim().Length == 0) first++;
        while (last >= first && lines[last].Trim().Length == 0) last--;
        return first > last ? "" : string.Join('\n', lines[first..(last + 1)]);
    }
}
