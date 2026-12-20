using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static WpfStudio.Workspace.TypeFileSyntax;

namespace WpfStudio.Workspace;

/// <summary>
/// "Move type to its own file", worked out: <paramref name="OldText"/> is the file without the type, <paramref name="NewText"/>
/// the new file. With <paramref name="IsRename"/> the type is the only one in its file, which is renamed instead and both texts are null.
/// <paramref name="ReplacesEmptyFile"/> means <paramref name="NewPath"/> exists already but holds nothing.
/// </summary>
public sealed record TypeFileMovePlan(string TypeName, string OldPath, string NewPath, string? OldText, string? NewText, bool IsRename = false, bool ReplacesEmptyFile = false);

/// <summary>
/// Moves the type at the caret to <c>Name.cs</c> beside its file. The new file is built from the old one's own text: its header,
/// the <c>#define</c>, <c>#nullable</c> and <c>#pragma warning</c> state at the type, the using directives the type needs, the same
/// namespace in the same form, and the type with its comments, attributes and the <c>#region</c> and <c>#if</c> lines that wrap only
/// it. Conditions that wrap more than the type are repeated around it. The old file keeps everything else and loses the usings
/// only the type needed. Text is copied, never reformatted, so line endings and indentation stay as they were.
/// </summary>
public static class TypeFileMover
{
    private static readonly string[] UnnecessaryUsingIds = ["CS8019", "CS0105", "CS8933"];

    /// <summary>Where the type at the caret would go, and the layout of what moves.</summary>
    public sealed record Target(MemberDeclarationSyntax Type, string Path, bool OnlyType, bool ReplacesEmptyFile);

    /// <summary>
    /// The type at the caret and its new file, or why it cannot move. <paramref name="existingText"/> answers the text of a file
    /// that exists (an open buffer or the disk), or null for one that does not.
    /// </summary>
    public static (Target? Target, string? Problem) Find(CompilationUnitSyntax root, string path, int position, Func<string, string?> existingText)
    {
        var file = Path.GetFileName(path);
        if (GeneratedPaths.IsIntermediate(path) || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase))
            return (null, $"{file} is generated. Move types in the source they are generated from.");
        if (TypeAt(root, position) is not { } type) return (null, "Put the caret in a class, record, struct, interface, enum or delegate declaration.");
        var name = Name(type);
        if (!IsTopLevel(type))
        {
            var outer = type.Ancestors().OfType<MemberDeclarationSyntax>().Last(IsType);
            return (null, $"{name} is nested inside {Name((MemberDeclarationSyntax)type.Parent!)}. Move {Name(outer)} instead; what it contains moves with it.");
        }
        if (type.ContainsDiagnostics) return (null, $"{name} has syntax errors. Fix them, then move it.");
        var types = TopLevelTypes(root);
        var only = types.Count == 1;
        var stem = FileStem(path);
        if (only && name == stem) return (null, $"{file} declares only {name} already.");
        if (file.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) && (only || name == stem[..^5]))
            return (null, $"{name} is the code-behind class of {stem}. Rename the view and its code-behind together in Solution Explorer.");
        var directory = Path.GetDirectoryName(path) ?? "";
        var parameters = TypeParameters(type);
        var plain = Path.Combine(directory, FileName(name, parameters, braces: false));
        // A generic type gives way to the non-generic type of its name, in this file or in the file already named after it.
        var braces = parameters.Count > 0 && (types.Any(other => other != type && Name(other) == name && TypeParameters(other).Count == 0)
            || !SamePath(plain, path) && existingText(plain) is { } taken && !string.IsNullOrWhiteSpace(taken));
        var target = Path.Combine(directory, FileName(name, parameters, braces));
        if (SamePath(target, path)) return (null, $"{name} is already in {file}. Put the caret in another type to move that one.");
        var existing = existingText(target);
        if (existing is not null && !string.IsNullOrWhiteSpace(existing)) return (null, $"{Path.GetFileName(target)} already exists. Rename or remove it first.");
        if (only && existing is not null) return (null, $"{Path.GetFileName(target)} exists but is empty. Delete it, then rename {file} after its type.");
        return (new Target(type, target, only, existing is not null), null);
    }

    /// <summary>Works out the move of the type at <paramref name="position"/>. Throws <see cref="InvalidOperationException"/> with the reason when it cannot move.</summary>
    public static async Task<TypeFileMovePlan> PlanAsync(Document document, int position, Func<string, string?> existingText, CancellationToken cancellationToken = default)
    {
        var path = document.FilePath ?? throw new InvalidOperationException("Save the file first: a type moves to a file beside it.");
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) as CompilationUnitSyntax
            ?? throw new InvalidOperationException("Open a C# source file first.");
        var text = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var (target, problem) = Find(root, path, position, existingText);
        if (target is null) throw new InvalidOperationException(problem);
        var name = Name(target.Type);
        if (target.OnlyType) return new(name, path, target.Path, null, null, IsRename: true);
        var layout = Layout.Of(root, text, target.Type);
        if (layout.Problem is { } placement) throw new InvalidOperationException(placement);
        if (await FileLocalProblemAsync(document, root, target.Type, cancellationToken).ConfigureAwait(false) is { } local) throw new InvalidOperationException(local);
        var usings = Usings(root);
        var candidateNew = Compose(root, text, layout, _ => true);
        var candidateOld = Remove(text, layout.Start, layout.End);
        // The compiler decides which usings each file needs, so that crefs, extension methods and attributes count as uses.
        var (originalUnused, oldUnused, newUnused) = await UnusedAsync(document, candidateOld, target.Path, candidateNew, cancellationToken).ConfigureAwait(false);
        // The new file holds only the usings of the file and of the namespaces around the type, in the same order, so its directive
        // numbers are translated back to the original file's before Compose leaves out the unused ones.
        var written = Enumerable.Range(0, usings.Count).Where(index => usings[index].Parent is CompilationUnitSyntax
            || layout.Namespaces.Contains(usings[index].Parent as BaseNamespaceDeclarationSyntax)).ToArray();
        var unusedInNew = newUnused.Where(index => index < written.Length).Select(index => written[index]).ToHashSet();
        var newText = Compose(root, text, layout, index => !unusedInNew.Contains(index));
        // The old file loses only the usings the move made unnecessary; ones nothing used before stay for the user to tidy.
        var oldText = RemoveUsings(candidateOld, CSharpSyntaxTree.ParseText(candidateOld, (CSharpParseOptions?)document.Project.ParseOptions, cancellationToken: cancellationToken),
            oldUnused.Where(index => !originalUnused.Contains(index) && index < usings.Count).ToHashSet(), cancellationToken);
        return new(name, path, target.Path, oldText, newText, ReplacesEmptyFile: target.ReplacesEmptyFile);
    }

    /// <summary>
    /// Why the move would break code that compiles now: a <c>file</c> type is visible only in its own file, so the moved type may not
    /// use one that stays, and a <c>file</c> type that moves may not be used by what stays. Null when neither happens.
    /// </summary>
    private static async Task<string?> FileLocalProblemAsync(Document document, CompilationUnitSyntax root, MemberDeclarationSyntax type, CancellationToken cancellationToken)
    {
        // Without a file type in the file there is nothing to find, and no semantic model is needed.
        if (!root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .OfType<MemberDeclarationSyntax>().Any(member => member.Modifiers.Any(SyntaxKind.FileKeyword))) return null;
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return null;
        var name = Name(type);
        var moved = model.GetDeclaredSymbol(type, cancellationToken) as INamedTypeSymbol;
        bool Inside(ISymbol symbol, SyntaxNode node) => symbol.DeclaringSyntaxReferences.Any(reference => reference.SyntaxTree == node.SyntaxTree && node.FullSpan.Contains(reference.Span));
        INamedTypeSymbol? FileType(SimpleNameSyntax use)
        {
            var info = model.GetSymbolInfo(use, cancellationToken);
            var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
            if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor) symbol = constructor.ContainingType;
            for (var current = symbol as INamedTypeSymbol ?? symbol?.ContainingType; current is not null; current = current.ContainingType)
                if (current.IsFileLocal) return current;
            return null;
        }
        foreach (var use in type.DescendantNodes(descendIntoTrivia: true).OfType<SimpleNameSyntax>())
            if (FileType(use) is { } local && !Inside(local, type))
                return $"{name} uses {local.Name}, which is declared with the file modifier and can only be used in this file. Move them together by hand, or remove file from {local.Name} first.";
        if (moved is null || !moved.IsFileLocal) return null;
        foreach (var use in root.DescendantNodes(descendIntoTrivia: true).OfType<SimpleNameSyntax>())
            if (!type.FullSpan.Contains(use.Span) && FileType(use) is { } local && SymbolEqualityComparer.Default.Equals(local.OriginalDefinition, moved.OriginalDefinition))
                return $"{name} is declared with the file modifier, and {Name(use.Ancestors().OfType<MemberDeclarationSyntax>().LastOrDefault(IsType) ?? type)} in this file uses it. Move them together by hand, or remove file from {name} first.";
        return null;
    }

    private static bool SamePath(string left, string right) => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>What moves: the lines from <see cref="Start"/> to <see cref="End"/>, inside the namespaces and conditions around them.</summary>
    internal sealed record Layout(int Start, int End, IReadOnlyList<BaseNamespaceDeclarationSyntax> Namespaces, string? Condition, IReadOnlyList<string> Directives, string? Problem)
    {
        public static Layout Of(CompilationUnitSyntax root, string text, MemberDeclarationSyntax type)
        {
            var name = Name(type);
            var leading = type.GetLeadingTrivia();
            var last = type.GetLastToken();
            var next = last.GetNextToken(includeZeroWidth: true);
            // #region and #if lines directly around the type, and the #endregion and #endif lines directly after it.
            var openers = new List<int>();
            for (var index = leading.Count - 1; index >= 0; index--)
            {
                if (!leading[index].IsDirective) continue;
                if (leading[index].IsKind(SyntaxKind.IfDirectiveTrivia) || leading[index].IsKind(SyntaxKind.RegionDirectiveTrivia)) openers.Add(index);
                else break;
            }
            var closers = new List<SyntaxTrivia>();
            foreach (var trivia in next.LeadingTrivia)
            {
                if (!trivia.IsDirective) continue;
                if (trivia.IsKind(SyntaxKind.EndIfDirectiveTrivia) || trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia)) closers.Add(trivia);
                else break;
            }
            // Pairs that wrap only this type move with it: the innermost opener with the first closer, and outwards.
            var matched = 0;
            while (matched < openers.Count && matched < closers.Count && Pairs(leading[openers[matched]], closers[matched])) matched++;
            var matchedOpeners = openers.Take(matched).Select(index => leading[index].SpanStart).ToHashSet();
            var lastOther = -1;
            for (var index = 0; index < leading.Count; index++)
                if (leading[index].IsDirective && !matchedOpeners.Contains(leading[index].SpanStart)) lastOther = index;
            var owned = lastOther + 1;
            while (owned < leading.Count && (leading[owned].IsKind(SyntaxKind.WhitespaceTrivia) || leading[owned].IsKind(SyntaxKind.EndOfLineTrivia))) owned++;
            var start = owned < leading.Count ? leading[owned].FullSpan.Start : type.SpanStart;
            if (type.GetFirstToken() == root.GetFirstToken() && HeaderEnd(root, text) is var header and > 0 && start < header)
            {
                start = header;
                while (start < type.SpanStart && IsBlank(text, start, LineEnd(text, start)) && LineEnd(text, start) <= type.SpanStart) start = LineEnd(text, start);
            }
            var blockStart = LineStart(text, start);
            var end = matched > 0 ? closers[matched - 1].Span.End : type.Span.End;
            var blockEnd = LineEnd(text, end);
            string? problem = null;
            var previous = type.GetFirstToken().GetPreviousToken();
            if (!IsBlank(text, blockStart, start) || previous.RawKind != 0 && previous.Span.End > blockStart
                || !next.IsKind(SyntaxKind.EndOfFileToken) && next.SpanStart < blockEnd)
                problem = $"{name} shares a line with other code. Put it on lines of its own, then move it.";
            return new(blockStart, blockEnd, TypeFileSyntax.Namespaces(type), OuterCondition(root, type.SpanStart, matchedOpeners), DirectiveState(root, blockStart), problem);
        }

        private static bool Pairs(SyntaxTrivia opener, SyntaxTrivia closer)
        {
            var kind = opener.IsKind(SyntaxKind.RegionDirectiveTrivia) ? SyntaxKind.EndRegionDirectiveTrivia : SyntaxKind.EndIfDirectiveTrivia;
            if (!closer.IsKind(kind) || opener.GetStructure() is not DirectiveTriviaSyntax start) return false;
            // An #if with an #elif or #else does not wrap only this type.
            var related = start.GetRelatedDirectives();
            return related.Count == 2 && related[1].SpanStart == closer.SpanStart;
        }

        /// <summary>The #if conditions the type sits in that also wrap other code, joined, or null when there are none.</summary>
        private static string? OuterCondition(CompilationUnitSyntax root, int position, HashSet<int> moving)
        {
            var frames = new List<(int Opener, List<string> Conditions, string Current)>();
            for (var directive = root.GetFirstDirective(); directive is not null && directive.SpanStart < position; directive = directive.GetNextDirective())
            {
                switch (directive)
                {
                    case IfDirectiveTriviaSyntax @if:
                        var condition = @if.Condition.ToString().Trim();
                        frames.Add((@if.SpanStart, [condition], condition));
                        break;
                    case ElifDirectiveTriviaSyntax elif when frames.Count > 0:
                        var frame = frames[^1];
                        var next = elif.Condition.ToString().Trim();
                        frames[^1] = (frame.Opener, [.. frame.Conditions, next], string.Join(" && ", frame.Conditions.Select(Not).Append(Group(next))));
                        break;
                    case ElseDirectiveTriviaSyntax when frames.Count > 0:
                        frames[^1] = frames[^1] with { Current = string.Join(" && ", frames[^1].Conditions.Select(Not)) };
                        break;
                    case EndIfDirectiveTriviaSyntax when frames.Count > 0:
                        frames.RemoveAt(frames.Count - 1);
                        break;
                }
            }
            var outer = frames.Where(frame => !moving.Contains(frame.Opener)).Select(frame => frame.Current).ToArray();
            return outer.Length switch { 0 => null, 1 => outer[0], _ => string.Join(" && ", outer.Select(Group)) };
        }

        private static bool IsSimple(string condition) => condition.All(character => char.IsLetterOrDigit(character) || character == '_');
        private static string Group(string condition) => IsSimple(condition) ? condition : $"({condition})";
        private static string Not(string condition) => "!" + Group(condition);

        /// <summary>The #define, #nullable and #pragma warning state in force where the moved lines start, as lines for the new file.</summary>
        private static IReadOnlyList<string> DirectiveState(CompilationUnitSyntax root, int position)
        {
            var defines = new List<string>();
            var nullable = new List<NullableDirectiveTriviaSyntax>();
            var disabled = new List<string>();
            var allDisabled = false;
            for (var directive = root.GetFirstDirective(); directive is not null && directive.SpanStart < position; directive = directive.GetNextDirective())
            {
                if (!directive.IsActive) continue;
                switch (directive)
                {
                    case DefineDirectiveTriviaSyntax or UndefDirectiveTriviaSyntax:
                        defines.Add(directive.ToString().Trim());
                        break;
                    case NullableDirectiveTriviaSyntax setting:
                        nullable.Add(setting);
                        break;
                    case PragmaWarningDirectiveTriviaSyntax pragma:
                        var codes = pragma.ErrorCodes.Select(code => code.ToString().Trim()).ToArray();
                        var disable = pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword);
                        if (codes.Length == 0)
                        {
                            allDisabled = disable;
                            disabled.Clear();
                        }
                        else if (disable) disabled.AddRange(codes.Where(code => !disabled.Contains(code)));
                        else disabled.RemoveAll(codes.Contains);
                        break;
                }
            }
            var lines = new List<string>(defines);
            // Only what follows the last setting for both contexts still counts; a lone restore is the project's default anyway.
            var from = nullable.FindLastIndex(setting => setting.TargetToken.IsKind(SyntaxKind.None));
            var effective = nullable.Skip(Math.Max(0, from)).ToArray();
            if (!(effective.Length == 1 && effective[0].SettingToken.IsKind(SyntaxKind.RestoreKeyword)))
                lines.AddRange(effective.Select(setting => "#nullable " + setting.SettingToken.ValueText + (setting.TargetToken.IsKind(SyntaxKind.None) ? "" : " " + setting.TargetToken.ValueText)));
            if (allDisabled) lines.Add("#pragma warning disable");
            if (disabled.Count > 0) lines.Add("#pragma warning disable " + string.Join(", ", disabled));
            return lines;
        }
    }

    /// <summary>
    /// The new file: header, directives, usings (those <paramref name="keep"/> accepts, by their index among all the file's usings),
    /// the namespaces in the form the old file writes them, and the moved lines.
    /// </summary>
    internal static string Compose(CompilationUnitSyntax root, string text, Layout layout, Func<int, bool> keep)
    {
        var eol = LineEnding(text);
        var output = new StringBuilder();
        var bom = text.Length > 0 && text[0] == '\uFEFF';
        if (bom) output.Append('\uFEFF');
        // Text copied from the first line must not bring the byte order mark a second time.
        int Skip(int position) => bom && position == 0 ? 1 : position;
        var header = text[(bom ? 1 : 0)..Math.Max(bom ? 1 : 0, HeaderEnd(root, text))].TrimEnd();
        if (header.Length > 0) output.Append(header).Append(eol).Append(eol);
        if (layout.Directives.Count > 0)
        {
            foreach (var line in layout.Directives) output.Append(line).Append(eol);
            output.Append(eol);
        }
        var usings = Usings(root);
        bool WriteUsings(SyntaxList<ExternAliasDirectiveSyntax> externs, SyntaxList<UsingDirectiveSyntax> block)
        {
            var wrote = false;
            foreach (var alias in externs)
            {
                output.Append(Indentation(text, alias.SpanStart)).Append(alias.WithoutTrivia().ToString()).Append(eol);
                wrote = true;
            }
            foreach (var directive in block)
            {
                var index = IndexOf(usings, directive);
                if (!keep(index)) continue;
                output.Append(Indentation(text, directive.SpanStart)).Append(directive.WithoutTrivia().ToString()).Append(eol);
                wrote = true;
            }
            if (wrote) output.Append(eol);
            return wrote;
        }
        WriteUsings(root.Externs, root.Usings);
        foreach (var space in layout.Namespaces)
        {
            if (space is FileScopedNamespaceDeclarationSyntax fileScoped)
                output.Append(text, Skip(LineStart(text, fileScoped.NamespaceKeyword.SpanStart)), fileScoped.SemicolonToken.Span.End - Skip(LineStart(text, fileScoped.NamespaceKeyword.SpanStart))).Append(eol).Append(eol);
            else if (space is NamespaceDeclarationSyntax block)
                output.Append(text, Skip(LineStart(text, block.NamespaceKeyword.SpanStart)), block.OpenBraceToken.Span.End - Skip(LineStart(text, block.NamespaceKeyword.SpanStart))).Append(eol);
            WriteUsings(space.Externs, space.Usings);
        }
        if (layout.Condition is { } condition) output.Append("#if ").Append(condition).Append(eol);
        output.Append(text, Skip(layout.Start), layout.End - Skip(layout.Start));
        if (layout.End == text.Length && !text.EndsWith('\n')) output.Append(eol);
        if (layout.Condition is not null) output.Append("#endif").Append(eol);
        foreach (var space in layout.Namespaces.Reverse().OfType<NamespaceDeclarationSyntax>())
            output.Append(Indentation(text, space.CloseBraceToken.SpanStart)).Append('}').Append(eol);
        return output.ToString();
    }

    private static int IndexOf(IReadOnlyList<UsingDirectiveSyntax> usings, UsingDirectiveSyntax directive)
    {
        for (var index = 0; index < usings.Count; index++)
            if (usings[index] == directive) return index;
        return -1;
    }

    /// <summary>
    /// The text without the lines from <paramref name="start"/> to <paramref name="end"/>, and without the blank line that would
    /// otherwise be left doubled, or left against a brace or the end of the file.
    /// </summary>
    internal static string Remove(string text, int start, int end)
    {
        var before = start;
        while (before > 0 && LineStart(text, before - 1) is var previous && IsBlank(text, previous, before)) before = previous;
        var after = end;
        while (after < text.Length && LineEnd(text, after) is var following && IsBlank(text, after, following)) after = following;
        var blankBefore = before < start;
        var blankAfter = after > end;
        var nextLine = text[after..LineEnd(text, after)].Trim();
        var previousLine = before == 0 ? "" : text[LineStart(text, before - 1)..before].Trim();
        if (blankBefore && (after >= text.Length || nextLine.StartsWith('}') || nextLine.StartsWith("#end", StringComparison.Ordinal))) start = before;
        else if (blankAfter && (blankBefore || before == 0 || previousLine.EndsWith('{'))) end = after;
        return string.Concat(text.AsSpan(0, start), text.AsSpan(end));
    }

    /// <summary>The text without the using directives at <paramref name="indexes"/>, each with its line, and the blank line after a group that is left empty.</summary>
    internal static string RemoveUsings(string text, SyntaxTree tree, IReadOnlySet<int> indexes, CancellationToken cancellationToken)
    {
        if (indexes.Count == 0) return text;
        var root = tree.GetRoot(cancellationToken);
        var usings = Usings(root);
        var removals = new List<(int Start, int End)>();
        foreach (var group in usings.Select((directive, index) => (Directive: directive, Index: index)).GroupBy(item => item.Directive.Parent))
        {
            var all = group.All(item => indexes.Contains(item.Index));
            foreach (var (directive, index) in group)
            {
                if (!indexes.Contains(index)) continue;
                var start = LineStart(text, directive.SpanStart);
                var end = LineEnd(text, directive.Span.End);
                if (!IsBlank(text, start, directive.SpanStart)) continue;
                removals.Add((start, end));
            }
            // A group of usings that is now empty takes the blank line that separated it from the code with it.
            if (all && removals.Count > 0)
            {
                var last = removals[^1].End;
                if (last < text.Length && IsBlank(text, last, LineEnd(text, last))) removals[^1] = (removals[^1].Start, LineEnd(text, last));
            }
        }
        var output = new StringBuilder(text);
        foreach (var (start, end) in removals.OrderByDescending(removal => removal.Start)) output.Remove(start, end - start);
        return output.ToString();
    }

    /// <summary>
    /// Which usings, by index, the compiler finds unnecessary: in the original file, in the old file without the type, and in the
    /// new file. A project that does not parse documentation comments is checked as if it did, so that crefs count as uses.
    /// </summary>
    private static async Task<(HashSet<int> Original, HashSet<int> Old, HashSet<int> New)> UnusedAsync(Document document, string oldText, string newPath, string newText, CancellationToken cancellationToken)
    {
        var project = document.Project;
        if (project.ParseOptions is CSharpParseOptions { DocumentationMode: DocumentationMode.None } options)
            project = project.WithParseOptions(options.WithDocumentationMode(DocumentationMode.Parse));
        var original = project.GetDocument(document.Id)!;
        var newId = DocumentId.CreateNewId(project.Id);
        var solution = project.Solution.WithDocumentText(document.Id, SourceText.From(oldText))
            .AddDocument(newId, Path.GetFileName(newPath), SourceText.From(newText), document.Folders, newPath);
        return (await UnusedAsync(original, cancellationToken).ConfigureAwait(false),
            await UnusedAsync(solution.GetDocument(document.Id)!, cancellationToken).ConfigureAwait(false),
            await UnusedAsync(solution.GetDocument(newId)!, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<HashSet<int>> UnusedAsync(Document document, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null) return [];
        var usings = Usings(root);
        var spans = model.GetDiagnostics(cancellationToken: cancellationToken).Where(diagnostic => UnnecessaryUsingIds.Contains(diagnostic.Id)).Select(diagnostic => diagnostic.Location.SourceSpan).ToArray();
        var unused = new HashSet<int>();
        for (var index = 0; index < usings.Count; index++)
            if (spans.Any(span => usings[index].Span.Contains(span))) unused.Add(index);
        return unused;
    }
}
