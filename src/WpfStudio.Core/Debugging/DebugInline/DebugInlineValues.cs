using System.Globalization;
using WpfStudio.Core.Text.StickyScopes;

namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>
/// The values the editor shows at the end of lines while the debugger is stopped: for each line of the enclosing member from its
/// first line down to the stopped line, the variables the line names, in the order it names them, each once, as <c>name = value</c>.
/// Lines below the stopped line show nothing, because what they assign has not happened yet.
/// <para>
/// A name counts when it is the whole name of a variable of the frame: not <c>x</c> in <c>order.x</c>, not a named argument's
/// label or a property pattern's member (<c>Total:</c>), not a member set by an object initializer (<c>new Order { Total = … }</c>).
/// <c>this.name</c>, and a bare name that is not a local, are members of <c>this</c> when those were supplied.
/// </para>
/// Everything here is computed once per stop (and again when the frame or the text changes), never while drawing.
/// </summary>
public static class DebugInlineValues
{
    /// <summary>A value longer than this is cut, with an ellipsis; a string keeps its closing quote.</summary>
    public const int MaxValueLength = 60;
    /// <summary>A line shows at most this many values, then "…".</summary>
    public const int MaxValuesPerLine = 4;
    /// <summary>The most lines read above the stopped line, however long the member.</summary>
    public const int MaxLines = 400;
    /// <summary>The prefix of a member of <c>this</c> in <see cref="Snapshot"/>'s keys.</summary>
    public const string MemberPrefix = "this.";
    /// <summary>How far back a brace looks for the <c>new</c> that makes it an object initializer.</summary>
    private const int InitializerLookBack = 64;

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal",
        "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null",
        "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte",
        "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while"
    };

    private static readonly string[] TypeKeywords = ["class", "struct", "interface", "record", "enum", "namespace"];

    /// <summary>
    /// The lines to annotate for a stop on the 1-based <paramref name="stoppedLine"/>: from the first line of the member around it
    /// (its signature, so the parameters show there) down to the stopped line, at most <see cref="MaxLines"/> lines. The member is
    /// found from the brace blocks sticky scroll and folding already read (<see cref="CSharpStickyScopes"/>), so no language
    /// service is asked. Top-level statements are read from the top of the file; in a type but outside any block, such as in an
    /// expression-bodied member, only the stopped line is annotated.
    /// </summary>
    public static (int First, int Last) RangeFor(string text, int stoppedLine)
    {
        var (first, _) = MemberAround(text, ref stoppedLine);
        return (Math.Max(first, stoppedLine - MaxLines + 1), stoppedLine);
    }

    /// <summary>
    /// The first and last line of the member around the 1-based <paramref name="stoppedLine"/>, where a pinned expression means
    /// what it meant when it was pinned: the whole file for top-level statements, and only the line itself in a type but outside
    /// any block.
    /// </summary>
    public static (int First, int Last) MemberAround(string text, int stoppedLine) => MemberAround(text, ref stoppedLine);

    // Leaves the stopped line within the text.
    private static (int First, int Last) MemberAround(string text, ref int stoppedLine)
    {
        if (stoppedLine < 1)
        {
            stoppedLine = 0;
            return (0, 0);
        }
        var scopes = CSharpStickyScopes.Build(text);
        var lines = new LineStarts(text);
        stoppedLine = Math.Min(stoppedLine, lines.Count);
        // The innermost scope around the line, then out through its parents to the outermost one that is not a type, a namespace
        // or a region: the member. A lambda or local function inside it belongs to it.
        int innermost = -1;
        for (int index = 0; index < scopes.Count; index++)
        {
            var scope = scopes[index];
            if (scope.HeaderLine > stoppedLine) break; // Ordered by header line.
            if (scope.EndLine >= stoppedLine && (innermost < 0 || scope.Depth > scopes[innermost].Depth)) innermost = index;
        }
        int member = -1;
        for (int index = innermost; index >= 0; index = scopes[index].Parent)
        {
            var header = lines.Line(scopes[index].HeaderLine);
            if (IsRegion(header)) continue;
            if (IsTypeDeclaration(header)) break;
            member = index;
        }
        // Top-level statements have no member around them: they are read from the top of the file.
        if (member >= 0) return (scopes[member].HeaderLine, scopes[member].EndLine);
        return innermost < 0 ? (1, lines.Count) : (stoppedLine, stoppedLine);
    }

    private static bool IsRegion(ReadOnlySpan<char> line) => line.TrimStart().StartsWith("#");

    /// <summary>A line declaring a type or namespace: one of their keywords as a word before any parenthesis (a primary constructor's).</summary>
    private static bool IsTypeDeclaration(ReadOnlySpan<char> line)
    {
        int cut = line.IndexOf('(');
        if (cut >= 0) line = line[..cut];
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0) line = line[..comment];
        foreach (var keyword in TypeKeywords)
        {
            for (int at = line.IndexOf(keyword, StringComparison.Ordinal); at >= 0; at = Next(line, keyword, at))
            {
                bool before = at == 0 || !IsNamePart(line[at - 1]);
                int after = at + keyword.Length;
                if (before && (after == line.Length || !IsNamePart(line[after]))) return true;
            }
        }
        return false;

        static int Next(ReadOnlySpan<char> line, string keyword, int at)
        {
            int next = line[(at + 1)..].IndexOf(keyword, StringComparison.Ordinal);
            return next < 0 ? -1 : at + 1 + next;
        }
    }

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// The notes for a stop on the 1-based <paramref name="stoppedLine"/> of <paramref name="text"/>. <paramref name="members"/>
    /// are the members of <c>this</c>, when the frame has one and they were read; <paramref name="previous"/> is
    /// <see cref="Snapshot"/> of the previous stop in the same frame, which marks the values that changed since.
    /// </summary>
    public static DebugInlineNotes Compute(string text, int stoppedLine, IReadOnlyList<DebugInlineVariable> locals, IReadOnlyList<DebugInlineVariable>? members = null,
        IReadOnlyDictionary<string, string>? previous = null, CancellationToken cancellationToken = default)
    {
        if (stoppedLine < 1 || text.Length == 0 || (locals.Count == 0 && (members is null || members.Count == 0))) return DebugInlineNotes.Empty;
        var (first, last) = RangeFor(text, stoppedLine);
        cancellationToken.ThrowIfCancellationRequested();
        int start = LineOffset(text, first), end = LineOffset(text, last + 1);
        var scanner = DebugInlineScanner.Scan(text, start, end, first);
        cancellationToken.ThrowIfCancellationRequested();

        var localValues = ByName(locals);
        var memberValues = members is null ? new Dictionary<string, DebugInlineVariable>(StringComparer.Ordinal) : ByName(members);
        var tokens = scanner.Tokens;
        var notes = new Dictionary<int, DebugInlineNote>();
        // Brackets open at each token: '(' '[' '{' with whether a brace is an object initializer's, and 'H' for a hole.
        var open = new Stack<(char Kind, bool Initializer)>();
        // Each line's values so far, kept by line rather than flushed when the line changes, so a token that arrived out of line
        // order could not drop a line's values.
        var building = new Dictionary<int, (List<DebugInlineValue> Values, HashSet<string> Seen, bool More)>();
        for (int index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            switch (token.Kind)
            {
                case DebugInlineTokenKind.HoleOpen: open.Push(('H', false)); continue;
                case DebugInlineTokenKind.HoleClose: PopTo(open, 'H'); continue;
                case DebugInlineTokenKind.Punctuation:
                    if (token.Text is "(" or "[") open.Push((token.Text[0], false));
                    else if (token.Text == "{") open.Push(('{', IsInitializerBrace(tokens, index)));
                    else if (token.Text == ")") PopTo(open, '(');
                    else if (token.Text == "]") PopTo(open, '[');
                    else if (token.Text == "}") PopTo(open, '{');
                    continue;
                case DebugInlineTokenKind.Identifier:
                    if (token.Line > last || (!token.Verbatim && Keywords.Contains(token.Text))) continue;
                    if (Resolve(index, open.Count > 0 && open.Peek().Initializer) is not { } found) continue;
                    if (token.Line < first) continue;
                    if (!building.TryGetValue(token.Line, out var line)) building[token.Line] = line = ([], new(StringComparer.Ordinal), false);
                    if (!line.Seen.Add(found.Key)) continue;
                    if (line.Values.Count == MaxValuesPerLine) { building[token.Line] = line with { More = true }; continue; }
                    bool changed = previous is not null && previous.TryGetValue(found.Key, out var before) && before != found.Variable.Value;
                    line.Values.Add(new(found.Label, Shorten(found.Variable.Value), changed));
                    continue;
            }
        }
        foreach (var (number, line) in building)
            if (line.Values.Count > 0) notes[number] = new DebugInlineNote(number, line.Values, line.More);
        return new DebugInlineNotes(first, last, notes, scanner.Steps);

        (string Key, string Label, DebugInlineVariable Variable)? Resolve(int index, bool inInitializer)
        {
            var name = tokens[index].Text;
            var before = index > 0 ? tokens[index - 1] : default;
            var after = index + 1 < tokens.Count ? tokens[index + 1] : default;
            if (before.Is("::") || after.Is("::")) return null;
            if (before.Is(".") || before.Is("?."))
            {
                // Only this.name is a variable of the frame; any other member access names a member of another object.
                var receiver = index > 1 ? tokens[index - 2] : default;
                var beforeReceiver = index > 2 ? tokens[index - 3] : default;
                if (!receiver.IsName("this") || beforeReceiver.Is(".") || beforeReceiver.Is("?.")) return null;
                return memberValues.TryGetValue(name, out var member) ? (MemberPrefix + name, MemberLabel(name), member) : null;
            }
            // A named argument or a property pattern's member: "(total: 3", "{ Total: > 3 }".
            if (after.Is(":") && (before.Is("(") || before.Is(",") || before.Is("{"))) return null;
            // A member an object initializer or a with expression sets: "new Order { Total = total }".
            if (after.Is("=") && inInitializer && (before.Is("{") || before.Is(","))) return null;
            if (localValues.TryGetValue(name, out var local)) return (name, name, local);
            return memberValues.TryGetValue(name, out var self) ? (MemberPrefix + name, MemberLabel(name), self) : null;
        }

        string MemberLabel(string name) => localValues.ContainsKey(name) ? MemberPrefix + name : name;
    }

    /// <summary>The offset of a 1-based line's first character; the text's length past its last line.</summary>
    private static int LineOffset(string text, int line)
    {
        int offset = 0;
        for (int current = 1; current < line; current++)
        {
            int next = text.IndexOf('\n', offset);
            if (next < 0) return text.Length;
            offset = next + 1;
        }
        return offset;
    }

    private static Dictionary<string, DebugInlineVariable> ByName(IReadOnlyList<DebugInlineVariable> variables)
    {
        var byName = new Dictionary<string, DebugInlineVariable>(variables.Count, StringComparer.Ordinal);
        foreach (var variable in variables) byName.TryAdd(variable.Name, variable); // An inner scope's variable comes first and hides an outer one.
        return byName;
    }

    private static void PopTo(Stack<(char Kind, bool Initializer)> open, char kind)
    {
        // Broken text can close what it never opened: only a matching bracket is taken off.
        if (open.Count > 0 && open.Peek().Kind == kind) open.Pop();
    }

    /// <summary>
    /// Whether the brace at <paramref name="index"/> starts an object or collection initializer (or a with expression's), where
    /// <c>Name = value</c> sets a member of the new object rather than a variable: after <c>new</c>, <c>with</c> or <c>=</c>, or after a
    /// <c>new</c> expression's type and arguments. A block after a keyword, a lambda arrow or a declaration is code.
    /// </summary>
    private static bool IsInitializerBrace(IReadOnlyList<DebugInlineToken> tokens, int index)
    {
        if (index == 0) return false;
        var before = tokens[index - 1];
        if (before.IsName("new") || before.IsName("with") || before.Is("=")) return true;
        if (before.Is("{") || before.Is(",")) return InitializerAround(tokens, index);
        if (before.Kind == DebugInlineTokenKind.Identifier ? Keywords.Contains(before.Text) : !(before.Is(")") || before.Is("]") || before.Is(">"))) return false;
        int depth = 0;
        for (int at = index - 1; at >= 0 && at >= index - InitializerLookBack; at--)
        {
            var token = tokens[at];
            if (token.Is(")") || token.Is("]")) depth++;
            else if (token.Is("(") || token.Is("[")) { if (--depth < 0) return false; }
            else if (depth == 0 && (token.Is(";") || token.Is("{") || token.Is("}") || token.Is("=>") || token.Kind is DebugInlineTokenKind.HoleOpen or DebugInlineTokenKind.HoleClose)) return false;
            else if (depth == 0 && token.IsName("new")) return true;
        }
        return false;
    }

    /// <summary>A brace after "{" or "," is a nested collection initializer's only inside an initializer; elsewhere it is a block.</summary>
    private static bool InitializerAround(IReadOnlyList<DebugInlineToken> tokens, int index)
    {
        int depth = 0;
        for (int at = index - 1; at >= 0 && at >= index - InitializerLookBack; at--)
        {
            var token = tokens[at];
            if (token.Is("}") || token.Is(")") || token.Is("]")) depth++;
            else if (token.Is("(") || token.Is("[")) { if (--depth < 0) return false; }
            else if (token.Is("{"))
            {
                if (--depth < 0) return IsInitializerBrace(tokens, at);
            }
            else if (depth == 0 && token.Is(";")) return false;
        }
        return false;
    }

    /// <summary>
    /// A value on one line, cut to <see cref="MaxValueLength"/> characters with an ellipsis. Line breaks and tabs become spaces;
    /// a quoted string that is cut keeps its closing quote, so it still reads as a string.
    /// </summary>
    public static string Shorten(string value)
    {
        if (value.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0) value = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        if (value.Length <= MaxValueLength) return value;
        bool quoted = value.Length >= 2 && value[0] == '"' && value[^1] == '"';
        string tail = quoted ? DebugInlineNote.Ellipsis + "\"" : DebugInlineNote.Ellipsis;
        int cut = MaxValueLength - tail.Length;
        if (char.IsHighSurrogate(value[cut - 1])) cut--;
        return string.Concat(value.AsSpan(0, cut), tail);
    }

    /// <summary>
    /// Every value of a stop by the key <see cref="Compute"/> compares: a local by its name, a member of <c>this</c> as
    /// <c>this.name</c>. Kept from one stop to the next by <see cref="DebugInlineHistory"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Snapshot(IReadOnlyList<DebugInlineVariable> locals, IReadOnlyList<DebugInlineVariable>? members = null)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var local in locals) values.TryAdd(local.Name, local.Value);
        if (members is not null) foreach (var member in members) values.TryAdd(MemberPrefix + member.Name, member.Value);
        return values;
    }

    /// <summary>What makes two stops' frames the same frame: the file and the method, whatever ids the debugger gave them.</summary>
    public static string FrameKey(string? path, string frameName) =>
        (path ?? "").ToUpperInvariant() + "|" + frameName.ToString(CultureInfo.InvariantCulture);
}
