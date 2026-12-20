using System.Text;

namespace WpfStudio.Api.GraphQL;

/// <summary>
/// Prettify: lays a query out the usual way, one selection per line indented by two spaces, arguments on the field's
/// line separated by commas, a blank line between definitions. It works on the tokens, so comments are kept, and
/// formatting its own output changes nothing.
/// </summary>
public static class GraphQLFormatter
{
    private const string Indent = "  ";

    public static string Format(string text)
    {
        var tokens = GraphQLLexer.Tokenize(text, keepComments: true);
        var output = new StringBuilder(text.Length + 64);
        // One entry per open bracket: true for the braces of a selection set, false for (, [ and an object value's {.
        var brackets = new Stack<bool>();
        int depth = 0;
        GraphQLToken? previous = null;
        bool lineStart = true;
        void Break()
        {
            while (output.Length > 0 && output[^1] == ' ') output.Length--;
            if (output.Length > 0) output.Append('\n');
            lineStart = true;
        }
        void Write(string value)
        {
            if (lineStart)
            {
                for (int i = 0; i < depth; i++) output.Append(Indent);
                lineStart = false;
            }
            output.Append(value);
        }
        foreach (var token in tokens)
        {
            if (token.Kind == GraphQLTokenKind.End) break;
            var inline = brackets.Count > 0 && !brackets.Peek();
            if (token.Kind == GraphQLTokenKind.Comment)
            {
                if (!lineStart && previous is { } last && SameLine(text, last.End, token.Start)) output.Append(' ');
                else if (!lineStart) Break();
                Write(token.Text.TrimEnd());
                Break();
                previous = token;
                continue;
            }
            if (token.Is("}") && brackets.Count > 0 && brackets.Peek())
            {
                brackets.Pop();
                depth = Math.Max(0, depth - 1);
                if (!lineStart) Break();
                Write("}");
                previous = token;
                continue;
            }
            if (!lineStart && previous is { } prior)
            {
                if (brackets.Count == 0 && prior.Is("}") && StartsDefinition(token))
                {
                    Break();
                    output.Append('\n');
                }
                else if (StartsSelection(token, prior, brackets)) Break();
                else if (inline && EndsValue(prior) && StartsValue(token)) output.Append(", ");
                else if (NeedsSpace(prior, token)) output.Append(' ');
            }
            Write(token.Text);
            if (token.Is("{"))
            {
                var selection = !inline && !(previous is { } p && (p.Is(":") || p.Is("[") || p.Is("=")));
                brackets.Push(selection);
                if (selection)
                {
                    depth++;
                    Break();
                }
            }
            else if (token.Is("(") || token.Is("[")) brackets.Push(false);
            else if ((token.Is(")") || token.Is("]") || token.Is("}")) && brackets.Count > 0 && !brackets.Peek()) brackets.Pop();
            previous = token;
        }
        while (output.Length > 0 && output[^1] is ' ' or '\n') output.Length--;
        return GraphQLQueryBuilder.LineEndingsOf(text, output.ToString());
    }

    private static bool SameLine(string text, int from, int to) => text.AsSpan(from, Math.Max(0, to - from)).IndexOfAny('\n', '\r') < 0;

    // A name, ... or a closing brace that begins the next selection, inside the braces of a selection set.
    private static bool StartsSelection(GraphQLToken token, GraphQLToken? previous, Stack<bool> brackets)
    {
        if (brackets.Count == 0 || !brackets.Peek() || previous is not { } before) return false;
        if (!(token.Kind == GraphQLTokenKind.Name || token.Is("..."))) return false;
        if (before.Is(":") || before.Is("@") || before.Is("...") || before.Is("{") || before.IsName("on")) return false;
        return before.Kind is GraphQLTokenKind.Name or GraphQLTokenKind.Int or GraphQLTokenKind.Float or GraphQLTokenKind.String or GraphQLTokenKind.BlockString || before.Is(")") || before.Is("}") || before.Is("]");
    }

    private static bool StartsDefinition(GraphQLToken token) =>
        token.Is("{") || token.IsName("query") || token.IsName("mutation") || token.IsName("subscription") || token.IsName("fragment");

    private static bool EndsValue(GraphQLToken token) =>
        token.Kind is GraphQLTokenKind.Name or GraphQLTokenKind.Int or GraphQLTokenKind.Float or GraphQLTokenKind.String or GraphQLTokenKind.BlockString
        || token.Is("]") || token.Is("}") || token.Is("!") || token.Is(")");

    private static bool StartsValue(GraphQLToken token) =>
        token.Kind is GraphQLTokenKind.Name or GraphQLTokenKind.Int or GraphQLTokenKind.Float or GraphQLTokenKind.String or GraphQLTokenKind.BlockString
        || token.Is("$") || token.Is("[") || token.Is("{");

    private static bool NeedsSpace(GraphQLToken previous, GraphQLToken token)
    {
        if (token.Is(":") || token.Is(")") || token.Is("]") || token.Is("!")) return false;
        if (previous.Is("(") || previous.Is("[") || previous.Is("$") || previous.Is("@")) return false;
        if (previous.Is("...")) return token.IsName("on") || token.Is("@") || token.Is("{");
        if (token.Is("(")) return false;
        if (token.Is("}") && previous.Is("{")) return false;
        return true;
    }
}
