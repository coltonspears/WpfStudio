using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>The text changes of removing declarations, per file, and what the review should say about them.</summary>
internal sealed record UnusedCodeRemovalPlan(IReadOnlyDictionary<string, (Document Document, SourceText Text, IReadOnlyList<TextChange> Changes)> Files,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Removes declarations Find unused code reported: each with its attributes and documentation comment, one declarator of a field that
/// declares several, every authored part of a partial type. A partial part left empty stays, and a file left with nothing but usings
/// and a namespace stays too: the change review cannot delete files, so the review says which. The result is compiled, and errors the
/// removal would add are reported as warnings rather than hidden.
/// </summary>
internal static class UnusedCodeRemoval
{
    public static async Task<UnusedCodeRemovalPlan> PlanAsync(Solution solution, IReadOnlyList<UnusedCodeTarget> targets, CancellationToken token)
    {
        if (targets.Count == 0) throw new ArgumentException("Choose something to remove.", nameof(targets));
        var removals = new Dictionary<string, (Document Document, List<(TextSpan Span, string Text)> Edits)>(StringComparer.OrdinalIgnoreCase);
        var fields = new Dictionary<SyntaxNode, (Document Document, HashSet<VariableDeclaratorSyntax> Removed)>();
        var enums = new Dictionary<EnumDeclarationSyntax, (Document Document, HashSet<EnumMemberDeclarationSyntax> Removed)>();
        var warnings = new List<string>();
        foreach (var target in targets)
        {
            token.ThrowIfCancellationRequested();
            var document = solution.GetDocumentIdsWithFilePath(Path.GetFullPath(target.Path)).Select(solution.GetDocument).OfType<Document>().FirstOrDefault()
                ?? throw new InvalidOperationException($"{Path.GetFileName(target.Path)} is no longer part of the loaded solution. Find unused code again.");
            var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException($"{document.Name} could not be read.");
            var identifier = target.Start >= 0 && target.Start < root.FullSpan.End ? root.FindToken(target.Start) : default;
            if (!identifier.IsKind(SyntaxKind.IdentifierToken) || identifier.ValueText != target.Name || identifier.SpanStart != target.Start)
                throw new InvalidOperationException($"{target.Name} is no longer where it was found in {document.Name}. Find unused code again.");
            var declaration = identifier.Parent;
            switch (declaration)
            {
                case VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax field } } variable:
                    if (!fields.TryGetValue(field, out var entry)) fields[field] = entry = (document, []);
                    entry.Removed.Add(variable);
                    break;
                case BaseTypeDeclarationSyntax or DelegateDeclarationSyntax:
                    var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
                    var type = model?.GetDeclaredSymbol(declaration, token) as INamedTypeSymbol
                        ?? throw new InvalidOperationException($"{target.Name} could not be resolved in {document.Name}.");
                    // Every part of a partial type goes; one written by a generator cannot be.
                    foreach (var part in type.DeclaringSyntaxReferences)
                    {
                        if (ToolkitMembers.IsGeneratedPath(part.SyntaxTree.FilePath))
                            throw new InvalidOperationException($"{type.Name} is partly generated ({Path.GetFileName(part.SyntaxTree.FilePath)}), so it cannot be removed here.");
                        var partDocument = solution.GetDocument(part.SyntaxTree) ?? throw new InvalidOperationException($"A part of {type.Name} is not in the loaded solution.");
                        var text = await partDocument.GetTextAsync(token).ConfigureAwait(false);
                        Add(removals, partDocument, Whole(await part.GetSyntaxAsync(token).ConfigureAwait(false), text), "");
                    }
                    break;
                case EnumMemberDeclarationSyntax member:
                    var enumText = await document.GetTextAsync(token).ConfigureAwait(false);
                    foreach (var span in EnumMember(member, enumText)) Add(removals, document, span, "");
                    var owner = (EnumDeclarationSyntax)member.Parent!;
                    if (!enums.TryGetValue(owner, out var removedMembers)) enums[owner] = removedMembers = (document, []);
                    removedMembers.Removed.Add(member);
                    break;
                case MemberDeclarationSyntax member when member is MethodDeclarationSyntax or PropertyDeclarationSyntax or EventDeclarationSyntax:
                    Add(removals, document, Whole(member, await document.GetTextAsync(token).ConfigureAwait(false)), "");
                    break;
                default:
                    throw new InvalidOperationException($"{target.Name} in {document.Name} is not a declaration that can be removed here.");
            }
        }
        foreach (var (field, (document, removed)) in fields)
        {
            var variables = ((BaseFieldDeclarationSyntax)field).Declaration.Variables;
            var text = await document.GetTextAsync(token).ConfigureAwait(false);
            if (variables.All(removed.Contains))
            {
                Add(removals, document, Whole(field, text), "");
                continue;
            }
            // One declarator of several: the others are written back as they were, separated as C# separates them.
            var kept = variables.Where(variable => !removed.Contains(variable)).Select(variable => variable.ToString());
            Add(removals, document, TextSpan.FromBounds(variables.First().SpanStart, variables.Last().Span.End), string.Join(", ", kept));
        }
        foreach (var (owner, (document, removed)) in enums)
            foreach (var (span, text) in await KeepValuesAsync(document, owner, removed, token).ConfigureAwait(false)) Add(removals, document, span, text);

        var files = new Dictionary<string, (Document Document, SourceText Text, IReadOnlyList<TextChange> Changes)>(StringComparer.OrdinalIgnoreCase);
        var after = solution;
        foreach (var (path, (document, edits)) in removals)
        {
            var text = await document.GetTextAsync(token).ConfigureAwait(false);
            var changes = Normalize(edits).Select(edit => new TextChange(edit.Span, edit.Text)).ToArray();
            files[path] = (document, text, changes);
            var changed = text.WithChanges(changes);
            foreach (var id in solution.GetDocumentIdsWithFilePath(document.FilePath!)) after = after.WithDocumentText(id, changed);
            if (await after.GetDocument(document.Id)!.GetSyntaxRootAsync(token).ConfigureAwait(false) is CompilationUnitSyntax unit
                && !unit.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).Any(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
                warnings.Add($"{document.Name} now declares no types. The change review cannot delete files, so the file stays with whatever usings and namespace it had: delete it in Solution Explorer if nothing else needs it.");
        }
        warnings.AddRange(await NewErrorsAsync(solution, after, token).ConfigureAwait(false));
        return new(files, warnings);
    }

    private static void Add(Dictionary<string, (Document Document, List<(TextSpan Span, string Text)> Edits)> removals, Document document, TextSpan span, string text)
    {
        string path = Path.GetFullPath(document.FilePath!);
        if (!removals.TryGetValue(path, out var entry)) removals[path] = entry = (document, []);
        entry.Edits.Add((span, text));
    }

    /// <summary>Removals that overlap become one; an edit inside a removal goes with it, as removing a type removes its members.</summary>
    private static List<(TextSpan Span, string Text)> Normalize(List<(TextSpan Span, string Text)> edits)
    {
        var result = new List<(TextSpan Span, string Text)>();
        foreach (var edit in edits.OrderBy(edit => edit.Span.Start).ThenByDescending(edit => edit.Span.Length))
        {
            if (result.Count > 0 && result[^1] is var last && edit.Span.Start < last.Span.End)
            {
                if (last.Text.Length == 0 && edit.Text.Length == 0) result[^1] = (TextSpan.FromBounds(last.Span.Start, Math.Max(last.Span.End, edit.Span.End)), "");
                else if (last.Text.Length == 0 && last.Span.Contains(edit.Span)) continue;
                else throw new InvalidOperationException("Two of the chosen removals overlap in a way that cannot be applied together. Remove them one at a time.");
                continue;
            }
            result.Add(edit);
        }
        return result;
    }

    /// <summary>
    /// A whole declaration: its attributes, its documentation comment, the indentation before it and the line break after it, and one
    /// of the blank lines around it when it stood between two.
    /// </summary>
    internal static TextSpan Whole(SyntaxNode node, SourceText text)
    {
        int start = node.SpanStart;
        var leading = node.GetLeadingTrivia();
        for (int i = leading.Count - 1; i >= 0; i--)
        {
            var trivia = leading[i];
            if (trivia.IsKind(SyntaxKind.WhitespaceTrivia)) continue;
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            {
                start = trivia.FullSpan.Start;
                continue;
            }
            break;
        }
        return Lines(TextSpan.FromBounds(start, node.Span.End), text);
    }

    /// <summary>Widens a span to whole lines when nothing else shares them, and keeps a single blank line where two would meet.</summary>
    private static TextSpan Lines(TextSpan span, SourceText text)
    {
        int start = span.Start, end = span.End;
        var first = text.Lines.GetLineFromPosition(start);
        if (IsBlank(text, first.Start, start)) start = first.Start;
        var last = text.Lines.GetLineFromPosition(end);
        if (IsBlank(text, end, last.End)) end = last.EndIncludingLineBreak;
        else return TextSpan.FromBounds(start, end);
        if (start != first.Start) return TextSpan.FromBounds(start, end);
        int lineNumber = first.LineNumber;
        if (lineNumber == 0 || end >= text.Length) return TextSpan.FromBounds(start, end);
        var previous = text.Lines[lineNumber - 1];
        string before = text.ToString(previous.Span).Trim();
        var next = text.Lines.GetLineFromPosition(end);
        string following = text.ToString(next.Span).Trim();
        // Between two blank lines, or first after an opening brace with a blank line below: one blank line goes too.
        if (before.Length == 0 && following.Length == 0 || before.EndsWith('{') && following.Length == 0) end = next.EndIncludingLineBreak;
        else if (before.Length == 0 && following.StartsWith('}')) start = previous.Start;
        return TextSpan.FromBounds(start, end);
    }

    private static bool IsBlank(SourceText text, int start, int end)
    {
        for (int i = start; i < end; i++) if (!char.IsWhiteSpace(text[i])) return false;
        return true;
    }

    /// <summary>
    /// Keeps every remaining member of an enum at the value it had. A member numbered implicitly after a removed one would otherwise
    /// move down by one, changing what is stored, sent or compared by number, so it is given its value; so is a member whose value was
    /// written in terms of a removed one. A [Flags] enum is treated the same way: its values stay exactly as they were.
    /// </summary>
    private static async Task<List<(TextSpan Span, string Text)>> KeepValuesAsync(Document document, EnumDeclarationSyntax owner, HashSet<EnumMemberDeclarationSyntax> removed,
        CancellationToken token)
    {
        var edits = new List<(TextSpan Span, string Text)>();
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (model is null) return edits;
        var removedSymbols = removed.Select(member => model.GetDeclaredSymbol(member, token)).OfType<IFieldSymbol>().ToHashSet<ISymbol>(SymbolEqualityComparer.Default);
        decimal? previous = null;
        foreach (var member in owner.Members)
        {
            if (removed.Contains(member)) continue;
            if (model.GetDeclaredSymbol(member, token) is not IFieldSymbol { HasConstantValue: true, ConstantValue: { } constant })
            {
                previous = null;
                continue;
            }
            decimal value = Convert.ToDecimal(constant, System.Globalization.CultureInfo.InvariantCulture);
            string literal = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (member.EqualsValue is { } equals)
            {
                if (equals.Value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(name => model.GetSymbolInfo(name, token).Symbol is { } used && removedSymbols.Contains(used)))
                    edits.Add((equals.Value.Span, literal));
            }
            else if ((previous is { } before ? before + 1 : 0) != value) edits.Add((new TextSpan(member.Identifier.Span.End, 0), " = " + literal));
            previous = value;
        }
        return edits;
    }

    /// <summary>An enum member with the comma after it, or the comma before it when it is the last and has none.</summary>
    private static IEnumerable<TextSpan> EnumMember(EnumMemberDeclarationSyntax member, SourceText text)
    {
        var members = ((EnumDeclarationSyntax)member.Parent!).Members;
        int index = members.IndexOf(member);
        var whole = Whole(member, text);
        if (index < members.SeparatorCount)
        {
            var separator = members.GetSeparator(index);
            yield return Lines(TextSpan.FromBounds(whole.Start, separator.Span.End), text);
            yield break;
        }
        yield return whole;
        if (index > 0) yield return members.GetSeparator(index - 1).Span;
    }

    /// <summary>Compiler errors the removal would add, in the changed projects and those that depend on them.</summary>
    private static async Task<IReadOnlyList<string>> NewErrorsAsync(Solution before, Solution after, CancellationToken token)
    {
        var affected = after.GetChanges(before).GetProjectChanges().Select(change => change.ProjectId).ToHashSet();
        var graph = after.GetProjectDependencyGraph();
        foreach (var project in affected.ToArray()) affected.UnionWith(graph.GetProjectsThatTransitivelyDependOnThisProject(project));
        var added = new List<string>();
        foreach (var projectId in affected)
        {
            var original = await before.GetProject(projectId)!.GetCompilationAsync(token).ConfigureAwait(false);
            var changed = await after.GetProject(projectId)!.GetCompilationAsync(token).ConfigureAwait(false);
            if (original is null || changed is null) continue;
            static string Key(Diagnostic diagnostic) => diagnostic.Id + "|" + diagnostic.GetMessage();
            var old = original.GetDiagnostics(token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).GroupBy(Key).ToDictionary(group => group.Key, group => group.Count());
            foreach (var group in changed.GetDiagnostics(token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).GroupBy(Key))
                if (group.Count() > old.GetValueOrDefault(group.Key))
                {
                    var first = group.First();
                    var where = first.Location.IsInSource ? $"{Path.GetFileName(first.Location.SourceTree!.FilePath)} line {first.Location.GetLineSpan().StartLinePosition.Line + 1}: " : "";
                    added.Add($"After this removal the compiler reports {first.Id} in {before.GetProject(projectId)!.Name}: {where}{first.GetMessage()}");
                }
        }
        return added.Take(10).ToArray();
    }
}
