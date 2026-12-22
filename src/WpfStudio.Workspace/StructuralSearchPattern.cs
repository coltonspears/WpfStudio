using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>What a structural search pattern was read as.</summary>
internal enum StructuralSearchShape { Expression, Statements, Member, CatchClause }

/// <summary>
/// C# text with <c>$name$</c> placeholders, read into a syntax tree. Each placeholder is replaced by an identifier no real code uses,
/// the text is parsed, and positions in errors are mapped back to the text as typed. A pattern is read as an expression, else as
/// one or more statements, else as a member declaration (also when the statements are one local function), else as a catch clause.
/// </summary>
internal sealed partial class StructuralSearchPattern
{
    internal const string Prefix = "__ssp_";
    internal static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    [GeneratedRegex(@"\$([A-Za-z_][A-Za-z0-9_]*)\$", RegexOptions.CultureInvariant)]
    internal static partial Regex PlaceholderSyntax();

    private StructuralSearchPattern(StructuralSearchShape shape, SyntaxNode root, IReadOnlyList<SyntaxNode> nodes, IReadOnlyList<string> names,
        IReadOnlyDictionary<string, StructuralSearchPlaceholderKind[]> possible, IReadOnlyDictionary<string, StructuralSearchPlaceholderKind> kinds)
    {
        Shape = shape;
        Root = root;
        Nodes = nodes;
        Names = names;
        Possible = possible;
        DefaultKinds = kinds;
        RequiredWords = [.. root.DescendantTokens().Where(token => (token.IsKind(SyntaxKind.IdentifierToken) && !IsPlaceholder(token.ValueText)) || SyntaxFacts.IsKeywordKind(token.Kind()))
            .Select(token => token.ValueText).Where(word => word.Length > 0).Distinct(StringComparer.Ordinal)];
    }

    public StructuralSearchShape Shape { get; }
    /// <summary>The parsed pattern: an expression without the parentheses around it, the block holding the statements, the member, or the catch clause.</summary>
    public SyntaxNode Root { get; }
    /// <summary>What a candidate is compared with: the expression, the statements in order, the member, or the catch clause.</summary>
    public IReadOnlyList<SyntaxNode> Nodes { get; }
    /// <summary>The placeholder names in the order they first appear.</summary>
    public IReadOnlyList<string> Names { get; }
    public IReadOnlyDictionary<string, StructuralSearchPlaceholderKind[]> Possible { get; }
    public IReadOnlyDictionary<string, StructuralSearchPlaceholderKind> DefaultKinds { get; }
    /// <summary>Identifiers and keywords every match contains, which a file's text must contain before its tree is worth reading.</summary>
    public IReadOnlyList<string> RequiredWords { get; }

    public static string ReadAsText(StructuralSearchShape shape) => shape switch
    {
        StructuralSearchShape.Expression => "an expression",
        StructuralSearchShape.Statements => "statements",
        StructuralSearchShape.Member => "a member declaration",
        _ => "a catch clause"
    };

    public static bool IsPlaceholder(string identifier) => identifier.StartsWith(Prefix, StringComparison.Ordinal);
    public static string NameOf(string identifier) => identifier[Prefix.Length..];

    /// <summary>Reads a pattern; on failure <paramref name="error"/> says why, with the line and column in the text as typed.</summary>
    public static StructuralSearchPattern? Read(string text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Write the code to find, with $name$ where anything may stand.";
            return null;
        }
        var attempts = new List<(StructuralSearchShape Shape, ParsedText Parsed)>();
        var expression = ParsedText.Parse(text, StructuralSearchShape.Expression);
        if (expression.Errors.Count == 0) return Build(expression, out error);
        attempts.Add((StructuralSearchShape.Expression, expression));
        var statements = ParsedText.Parse(text, StructuralSearchShape.Statements);
        bool localFunction = statements.Errors.Count == 0 && statements.Nodes is [LocalFunctionStatementSyntax];
        if (statements.Errors.Count == 0 && !localFunction) return Build(statements, out error);
        var member = ParsedText.Parse(text, StructuralSearchShape.Member);
        if (member.Errors.Count == 0) return Build(member, out error);
        if (localFunction) return Build(statements, out error);
        attempts.Add((StructuralSearchShape.Statements, statements));
        attempts.Add((StructuralSearchShape.Member, member));
        if (text.TrimStart().StartsWith("catch", StringComparison.Ordinal))
        {
            var clause = ParsedText.Parse(text, StructuralSearchShape.CatchClause);
            if (clause.Errors.Count == 0) return Build(clause, out error);
            error = clause.Describe("a catch clause");
            return null;
        }
        // The reading that got furthest before its first error is the one the user most likely meant.
        var best = attempts.OrderByDescending(attempt => attempt.Parsed.FirstErrorOffset).First();
        error = best.Parsed.Describe(ReadAsText(best.Shape));
        return null;
    }

    /// <summary>Checks that a replacement reads as the same kind of code as the pattern, and uses only the pattern's placeholders.</summary>
    public string? CheckReplacement(string replacement)
    {
        foreach (Match match in PlaceholderSyntax().Matches(replacement))
            if (!Possible.ContainsKey(match.Groups[1].Value))
                return $"${match.Groups[1].Value}$ is not in the pattern, so nothing is known to put there.";
        if (string.IsNullOrWhiteSpace(replacement) && Shape == StructuralSearchShape.Statements) return null;
        var parsed = ParsedText.Parse(replacement, Shape);
        return parsed.Errors.Count == 0 ? null : "The replacement " + parsed.Describe(ReadAsText(Shape))[0..1].ToLowerInvariant() + parsed.Describe(ReadAsText(Shape))[1..];
    }

    private static StructuralSearchPattern? Build(ParsedText parsed, out string? error)
    {
        error = null;
        var nodes = parsed.Nodes;
        if (nodes.Count == 1 && nodes[0] is ExpressionSyntax lone && Unparenthesize(lone) is IdentifierNameSyntax only && IsPlaceholder(only.Identifier.ValueText)
            || nodes.All(node => node is ExpressionStatementSyntax { Expression: IdentifierNameSyntax name } && IsPlaceholder(name.Identifier.ValueText)))
        {
            error = "The pattern is only placeholders, which would match everything. Write some code around them.";
            return null;
        }
        var names = new List<string>();
        var possible = new Dictionary<string, StructuralSearchPlaceholderKind[]>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, StructuralSearchPlaceholderKind>(StringComparer.Ordinal);
        foreach (var token in parsed.Root.DescendantTokens())
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) || !IsPlaceholder(token.ValueText)) continue;
            var name = NameOf(token.ValueText);
            var (here, preferred) = Classify(token);
            if (!possible.TryGetValue(name, out var before))
            {
                names.Add(name);
                possible[name] = here;
                kinds[name] = preferred;
                continue;
            }
            var common = before.Intersect(here).ToArray();
            if (common.Length == 0)
            {
                error = $"${name}$ stands for different kinds of code in different places. Use another name for one of them.";
                return null;
            }
            possible[name] = common;
            if (!common.Contains(kinds[name])) kinds[name] = common.Contains(preferred) ? preferred : common[0];
        }
        return new(parsed.Shape, parsed.Root, nodes, names, possible, kinds);
    }

    /// <summary>What a placeholder can stand for where it stands, and what it most likely stands for.</summary>
    internal static (StructuralSearchPlaceholderKind[] Possible, StructuralSearchPlaceholderKind Preferred) Classify(SyntaxToken token)
    {
        if (token.Parent is ParameterSyntax { Type: IdentifierNameSyntax type } && type.Identifier.ValueText == token.ValueText)
            return ([StructuralSearchPlaceholderKind.Arguments], StructuralSearchPlaceholderKind.Arguments);
        if (token.Parent is not IdentifierNameSyntax name)
            return ([StructuralSearchPlaceholderKind.Identifier], StructuralSearchPlaceholderKind.Identifier);
        switch (name.Parent)
        {
            case ExpressionStatementSyntax statement when statement.Expression == name:
                return ([StructuralSearchPlaceholderKind.Statements], StructuralSearchPlaceholderKind.Statements);
            case ParameterSyntax parameter when parameter.Type == name && parameter.Identifier.ValueText == token.ValueText:
                return ([StructuralSearchPlaceholderKind.Arguments], StructuralSearchPlaceholderKind.Arguments);
            case ArgumentSyntax argument when argument.Expression == name && argument.NameColon is null && argument.RefKindKeyword.IsKind(SyntaxKind.None):
                bool alone = argument.Parent is BaseArgumentListSyntax { Arguments.Count: 1 };
                return ([StructuralSearchPlaceholderKind.Expression, StructuralSearchPlaceholderKind.Identifier, StructuralSearchPlaceholderKind.Arguments],
                    alone ? StructuralSearchPlaceholderKind.Arguments : StructuralSearchPlaceholderKind.Expression);
            case MemberAccessExpressionSyntax access when access.Name == name:
            case MemberBindingExpressionSyntax:
            case QualifiedNameSyntax qualified when qualified.Right == name:
            case NameColonSyntax or NameEqualsSyntax:
                return ([StructuralSearchPlaceholderKind.Identifier], StructuralSearchPlaceholderKind.Identifier);
        }
        if (SyntaxFacts.IsInTypeOnlyContext(name))
            return ([StructuralSearchPlaceholderKind.Type, StructuralSearchPlaceholderKind.Identifier], StructuralSearchPlaceholderKind.Type);
        return ([StructuralSearchPlaceholderKind.Expression, StructuralSearchPlaceholderKind.Identifier], StructuralSearchPlaceholderKind.Expression);
    }

    internal static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
        return expression;
    }

    /// <summary>
    /// Pattern or replacement text with its placeholders swapped for identifiers, parsed as one shape. A placeholder alone in a
    /// statement position gets a semicolon so that it reads as a statement; one that stands where a parameter needs a name is
    /// written twice, as a parameter's type and name.
    /// </summary>
    internal sealed class ParsedText
    {
        private readonly List<(int Substituted, int Original, int SubstitutedLength, int OriginalLength)> _pieces = [];
        private readonly string _original;
        private int _offset;
        /// <summary>True for a replacement already filled with the matched code: <c>$name$</c> in it is that code's own text, never a placeholder.</summary>
        private bool _filled;

        private ParsedText(string original, StructuralSearchShape shape)
        {
            _original = original;
            Shape = shape;
        }

        public StructuralSearchShape Shape { get; }
        public SyntaxNode Root { get; private set; } = null!;
        public IReadOnlyList<SyntaxNode> Nodes { get; private set; } = [];
        public IReadOnlyList<(int Start, string Id, string Message)> Errors { get; private set; } = [];
        public string Text { get; private set; } = "";
        /// <summary>Where the parsed text starts within <see cref="Text"/>: the wrapping a statement or catch clause is read in.</summary>
        public int Offset => _offset;
        public int FirstErrorOffset => Errors.Count == 0 ? int.MaxValue : ToOriginal(Errors.Min(error => error.Start));

        public static ParsedText Parse(string text, StructuralSearchShape shape)
        {
            // A placeholder at the start of a statement and followed by more code is read first as part of that statement
            // ($T$ x = 1;), and only when that does not parse as a statement of its own ($rest$ return;).
            var strict = Parse(text, shape, loose: false);
            if (strict.Errors.Count == 0 || shape == StructuralSearchShape.Expression) return strict;
            var loose = Parse(text, shape, loose: true);
            return loose.Errors.Count == 0 ? loose : strict;
        }

        /// <summary>
        /// Reads a filled replacement as <paramref name="shape"/>, as it is: the code a placeholder bound can hold <c>$name$</c>
        /// itself, in a string or a comment, which must come out exactly as it went in.
        /// </summary>
        public static ParsedText ParseFilled(string text, StructuralSearchShape shape)
        {
            var parsed = new ParsedText(text, shape) { _filled = true };
            parsed.Run([], loose: false);
            return parsed;
        }

        private static ParsedText Parse(string text, StructuralSearchShape shape, bool loose)
        {
            var parameters = new HashSet<int>();
            ParsedText parsed;
            // A placeholder standing for parameters reads as a type without a name ("Identifier expected" just after it): it is
            // written as a type and a name instead, and the text read again.
            while (true)
            {
                parsed = new ParsedText(text, shape);
                parsed.Run(parameters, loose);
                var added = false;
                foreach (var error in parsed.Errors.Where(error => error.Id == "CS1001"))
                {
                    int at = error.Start;
                    for (int index = 0; index < parsed._occurrenceEnds.Count; index++)
                    {
                        int end = parsed._occurrenceEnds[index];
                        if (end <= at && parsed.Text.AsSpan(end, at - end).IsWhiteSpace() && parameters.Add(index)) added = true;
                    }
                }
                if (!added) return parsed;
            }
        }

        private readonly List<int> _occurrenceEnds = [];

        private void Run(HashSet<int> parameters, bool loose)
        {
            var builder = new StringBuilder();
            string open = Shape switch { StructuralSearchShape.Statements => "{\n", StructuralSearchShape.CatchClause => "try { }\n", _ => "" };
            builder.Append(open);
            _offset = open.Length;
            int copied = 0, occurrence = 0;
            foreach (Match match in _filled ? Enumerable.Empty<Match>() : PlaceholderSyntax().Matches(_original))
            {
                Copy(builder, copied, match.Index);
                string identifier = Prefix + match.Groups[1].Value;
                string replacement = parameters.Contains(occurrence) ? identifier + " " + identifier : identifier;
                if (Shape != StructuralSearchShape.Expression && StandsAlone(_original, match.Index, match.Index + match.Length, loose)) replacement += ";";
                _pieces.Add((builder.Length, match.Index, replacement.Length, match.Length));
                builder.Append(replacement);
                _occurrenceEnds.Add(builder.Length);
                copied = match.Index + match.Length;
                occurrence++;
            }
            Copy(builder, copied, _original.Length);
            if (Shape == StructuralSearchShape.Statements) builder.Append("\n}");
            Text = builder.ToString();
            switch (Shape)
            {
                case StructuralSearchShape.Expression:
                    var expression = SyntaxFactory.ParseExpression(Text, options: ParseOptions);
                    Root = Unparenthesize(expression);
                    Nodes = [Root];
                    Errors = Problems(expression);
                    break;
                case StructuralSearchShape.Statements:
                    var statement = SyntaxFactory.ParseStatement(Text, options: ParseOptions);
                    Root = statement;
                    Nodes = statement is BlockSyntax block ? [.. block.Statements] : [];
                    Errors = Problems(statement);
                    break;
                case StructuralSearchShape.Member:
                    var member = SyntaxFactory.ParseMemberDeclaration(Text, options: ParseOptions);
                    if (member is null)
                    {
                        Root = SyntaxFactory.ParseCompilationUnit(Text, options: ParseOptions);
                        Errors = [.. Problems(Root).DefaultIfEmpty((0, "", Unreadable))];
                        break;
                    }
                    Root = member;
                    Nodes = [member];
                    Errors = Problems(member);
                    break;
                default:
                    var wrapped = SyntaxFactory.ParseStatement(Text, options: ParseOptions);
                    Root = wrapped;
                    Errors = Problems(wrapped);
                    if (Errors.Count == 0 && wrapped is TryStatementSyntax { Catches: [var clause], Finally: null })
                    {
                        Root = clause;
                        Nodes = [clause];
                    }
                    else if (Errors.Count == 0) Errors = [(_offset, "", Unreadable)];
                    break;
            }
        }

        private const string Unreadable = "this is not one piece of code of that kind";

        private static IReadOnlyList<(int Start, string Id, string Message)> Problems(SyntaxNode node) =>
            [.. node.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)
                .Select(diagnostic => (diagnostic.Location.SourceSpan.Start, diagnostic.Id, diagnostic.GetMessage(CultureInfo.InvariantCulture)))];

        private void Copy(StringBuilder builder, int from, int to)
        {
            if (to <= from) return;
            _pieces.Add((builder.Length, from, to - from, to - from));
            builder.Append(_original, from, to - from);
        }

        /// <summary>
        /// True when only a block's brace, a semicolon or the text's edge stands on either side of a placeholder; read
        /// <paramref name="loose"/>ly, also when the next statement starts right after it.
        /// </summary>
        private static bool StandsAlone(string text, int start, int end, bool loose)
        {
            int before = start - 1;
            while (before >= 0 && char.IsWhiteSpace(text[before])) before--;
            int after = end;
            while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
            bool openSide = before < 0 || text[before] is '{' or ';' or '}';
            bool closeSide = after >= text.Length || text[after] == '}' || loose && (char.IsLetter(text[after]) || text[after] is '_' or '@' or '$' or '{');
            return openSide && closeSide;
        }

        /// <summary>Maps an offset in <see cref="Text"/> to the text as typed.</summary>
        public int ToOriginal(int offset)
        {
            for (int index = _pieces.Count - 1; index >= 0; index--)
            {
                var piece = _pieces[index];
                if (offset < piece.Substituted) continue;
                if (piece.SubstitutedLength == piece.OriginalLength) return piece.Original + Math.Min(offset - piece.Substituted, piece.OriginalLength);
                return offset >= piece.Substituted + piece.SubstitutedLength ? piece.Original + piece.OriginalLength : piece.Original;
            }
            return 0;
        }

        /// <summary>"Could not be read as an expression: ; expected (line 1, column 9)."</summary>
        public string Describe(string readAs)
        {
            if (Errors.Count == 0) return "";
            var error = Errors[0];
            int at = Math.Clamp(ToOriginal(error.Start), 0, _original.Length);
            int line = 1, column = 1;
            for (int index = 0; index < at; index++)
            {
                if (_original[index] == '\n')
                {
                    line++;
                    column = 1;
                }
                else if (_original[index] != '\r') column++;
            }
            var message = error.Message.Replace(Prefix, "$", StringComparison.Ordinal);
            return $"Could not be read as {readAs}: {message} (line {line}, column {column}).";
        }
    }
}
