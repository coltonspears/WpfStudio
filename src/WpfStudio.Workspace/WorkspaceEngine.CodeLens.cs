using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private const int CodeLensDeclarations = CodeLensResult.MaximumDeclarations;
    private static readonly TimeSpan CodeLensBudget = TimeSpan.FromSeconds(12);
    /// <summary>Searches that run at once. Each one uses several cores for part of its time, and the analysis of what is being typed needs some too.</summary>
    private static readonly int CodeLensSearches = Math.Clamp(Environment.ProcessorCount / 3, 1, 6);
    // Counts are asked for after every pause in typing, and the watcher and its periodic check already report what changes on disk.
    private static readonly TimeSpan DiskVerificationHolds = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Reference counts for a file's declarations. Finding references searches the whole solution, and this is asked for after
    /// every pause in typing, so a declaration is only counted again when an edit has touched its name or something bigger changed.
    /// </summary>
    public async Task<CodeLensResult> GetCodeLensAsync(DocumentRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var path = Path.GetFullPath(request.Path);
        var document = GetDocument(request.Path, request.Version);
        var declarations = await DeclarationsAsync(document, cancellationToken).ConfigureAwait(false);
        if (declarations is null) return new(request.Version, [], false, "The document could not be analyzed.");

        CodeLensCounts.File known;
        Dictionary<string, CountedReferences> counts;
        HashSet<string> changedNames;
        Dictionary<string, TimeSpan> outOfBudget;
        long edits;
        lock (_gate)
        {
            known = _codeLensCounts.For(path);
            counts = new(known.Counts, StringComparer.Ordinal);
            changedNames = new(known.ChangedNames, StringComparer.Ordinal);
            outOfBudget = new(known.OutOfBudget, StringComparer.Ordinal);
            edits = known.Edits;
            if (declarations.Take(CodeLensDeclarations).All(found => IsCounted(found.Symbol, counts, changedNames)) && counts.Count > 0)
                return new(request.Version, Entries(declarations, counts, document), known.Complete, known.Status);
        }

        // One XAML scan serves every declaration in the file.
        var snapshot = await CaptureSymbolSnapshotAsync(new SymbolReferenceRequest(request.Path, 0, request.Version), acceptRecentVerification: true, cancellationToken).ConfigureAwait(false);
        var solution = snapshot.Solution;
        document = solution.GetDocumentIdsWithFilePath(path).Select(solution.GetDocument).FirstOrDefault()
            ?? throw new FileNotFoundException("This file is not part of the loaded C# workspace.", request.Path);
        declarations = await DeclarationsAsync(document, cancellationToken).ConfigureAwait(false);
        if (declarations is null) return new(request.Version, [], false, "The document could not be analyzed.");
        var identities = new Dictionary<ISymbol, string?>(SymbolEqualityComparer.Default);
        var xaml = new Dictionary<string, HashSet<(string Path, int Start)>>(StringComparer.Ordinal);
        foreach (var file in snapshot.Files)
        foreach (var occurrence in file.Occurrences)
            if (await IdentityAsync(occurrence.Symbol, solution, identities, cancellationToken).ConfigureAwait(false) is { } key)
                (xaml.TryGetValue(key, out var uses) ? uses : xaml[key] = []).Add((file.Path.ToUpperInvariant(), occurrence.Start)); // Linked contexts count once.

        var complete = declarations.Length <= CodeLensDeclarations && snapshot.Complete;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(CodeLensBudget);
        long budgetStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var exhausted = new ConcurrentDictionary<string, TimeSpan>(StringComparer.Ordinal);
        var searched = new ConcurrentDictionary<string, CountedReferences>(StringComparer.Ordinal);
        // Whether every declaration this pass set out to count was counted. The result can still be incomplete for other reasons,
        // such as a multi-targeted project or more declarations than are counted at all.
        var uncounted = declarations.Take(CodeLensDeclarations).Select(declaration => declaration.Symbol)
            .Where(symbol => !IsCounted(symbol, counts, changedNames)).DistinctBy(CountKey).ToArray(); // A partial type can be declared twice in a file.
        await Parallel.ForEachAsync(uncounted, new ParallelOptions { MaxDegreeOfParallelism = CodeLensSearches, CancellationToken = cancellationToken }, async (symbol, _) =>
        {
            if (budget.IsCancellationRequested) return;
            var key = CountKey(symbol);
            // Searching again with no more time than the last search ran out of ends the same way, a full budget of work later.
            // An implementation of IDisposable.Dispose is one: its references are every Dispose call in the solution.
            if (!SearchAgain(outOfBudget.TryGetValue(key, out var ran) ? ran : null, Related(symbol).Any(related => Touched(related, changedNames)),
                CodeLensBudget - System.Diagnostics.Stopwatch.GetElapsedTime(budgetStarted)))
                return;
            long searchStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                int references = 0, xamlReferences = 0;
                string? xamlName = null;
                foreach (var related in Related(symbol))
                {
                    var uses = (await SymbolFinder.FindReferencesAsync(related, solution, budget.Token).ConfigureAwait(false)).ToArray();
                    references += uses.SelectMany(reference => reference.Locations)
                        .Count(location => location.Location.IsInSource && location.Document.FilePath is { } locationPath && !IsGenerated(locationPath) && !location.IsImplicit);
                    var family = await SymbolFamilyAsync(related, uses, solution, budget.Token).ConfigureAwait(false);
                    int xamlUses = family.Keys.SelectMany(member => xaml.GetValueOrDefault(member) ?? []).Distinct().Count();
                    xamlReferences += xamlUses;
                    if (xamlUses > 0 && !SymbolEqualityComparer.Default.Equals(related, symbol)) xamlName = related.Name;
                }
                searched[key] = new(references, xamlReferences, xamlName);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                exhausted[key] = System.Diagnostics.Stopwatch.GetElapsedTime(searchStarted);
            }
        }).ConfigureAwait(false);
        foreach (var (key, count) in searched) counts[key] = count;
        bool countedAll = uncounted.All(symbol => searched.ContainsKey(CountKey(symbol)));
        complete &= countedAll;
        EnsureSymbolSnapshotCurrent(snapshot);
        var status = complete ? null : "Some counts are missing: " + string.Join(" ", BoundedWarnings(snapshot.Warnings).DefaultIfEmpty("the analysis budget was reached."));
        lock (_gate)
        {
            if (_codeLensCounts.IsCurrent(path, known))
            {
                foreach (var (key, count) in counts) { known.Counts[key] = count; known.OutOfBudget.Remove(key); }
                foreach (var (key, ran) in exhausted) known.OutOfBudget[key] = ran;
                // Names touched while this counted may have been missed, so they stay for next time. Cleared once they have been counted,
                // even when the result is incomplete for another reason: kept, they would have every later pause count them again.
                if (known.Edits == edits && countedAll) known.ChangedNames.Clear();
                known.Complete = complete;
                known.Status = status;
            }
        }
        return new(request.Version, Entries(declarations, counts, document), complete, status, searched.Count);
    }

    private static async Task<(ISymbol Symbol, SyntaxToken Identifier)[]?> DeclarationsAsync(Document document, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null) return null;
        return LensDeclarations(root)
            .Select(found => (Symbol: model.GetDeclaredSymbol(found.Declaration, cancellationToken)!, found.Identifier)).Where(found => found.Symbol is not null)
            .Take(CodeLensDeclarations + 1).ToArray();
    }

    private static IReadOnlyList<CodeLensEntry> Entries((ISymbol Symbol, SyntaxToken Identifier)[] declarations, Dictionary<string, CountedReferences> counts, Document document)
    {
        if (!document.TryGetText(out var text)) return [];
        var entries = new List<CodeLensEntry>();
        bool hasTests = TestMethods.HasFramework(document.Project);
        foreach (var (symbol, identifier) in declarations.Take(CodeLensDeclarations))
        {
            // One that was not counted in time is sent all the same: the editor already left room for its row.
            bool counted = counts.TryGetValue(CountKey(symbol), out var count);
            // The editor shows the lens above the declaration's first line and Git history for all of its lines.
            var span = DeclarationSpan(identifier);
            entries.Add(new(text.Lines.GetLinePosition(identifier.SpanStart).Line + 1, identifier.SpanStart, symbol.Name, count.References, count.XamlReferences, count.XamlName,
                text.Lines.GetLinePosition(span.Start).Line + 1, text.Lines.GetLinePosition(span.End).Line + 1, hasTests ? TestMethods.LensOf(symbol) : null, counted));
        }
        return entries;
    }

    /// <summary>
    /// Whether to search for a declaration's references that are not counted. One whose last search ran out of the budget after
    /// <paramref name="ran"/> is searched again once an edit touches its name, as a counted one is, or when over a second more
    /// than it had remains: with less, it would run out the same way.
    /// </summary>
    internal static bool SearchAgain(TimeSpan? ran, bool touched, TimeSpan remaining) =>
        ran is not { } before || touched || remaining > before + TimeSpan.FromSeconds(1);

    private static string CountKey(ISymbol symbol) => symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString();

    private static bool IsCounted(ISymbol symbol, Dictionary<string, CountedReferences> counts, HashSet<string> changedNames) =>
        counts.ContainsKey(CountKey(symbol)) && !Related(symbol).Any(related => Touched(related, changedNames));

    // A use names the symbol itself, except an attribute used without its suffix and a constructor, which is named after its type.
    private static bool Touched(ISymbol symbol, HashSet<string> changedNames) =>
        changedNames.Contains(symbol.Name)
        || symbol is INamedTypeSymbol && symbol.Name.EndsWith("Attribute", StringComparison.Ordinal) && changedNames.Contains(symbol.Name[..^"Attribute".Length])
        || symbol is IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } type } && changedNames.Contains(type.Name);

    /// <summary>
    /// The declarations that get lenses, from syntax alone. The editor leaves room for their rows before the first answer arrives,
    /// and finds them with <c>CSharpDeclarations.Find</c> in WpfStudio.Core, so a change here needs the same one there.
    /// </summary>
    internal static IEnumerable<(SyntaxNode Declaration, SyntaxToken Identifier)> LensDeclarations(SyntaxNode root) =>
        root.DescendantNodes(node => node is not (BlockSyntax or ArrowExpressionClauseSyntax or AccessorListSyntax)).Select(Declared).OfType<(SyntaxNode, SyntaxToken)>();

    /// <summary>The whole declaration a lens is for, attributes included.</summary>
    internal static TextSpan DeclarationSpan(SyntaxToken identifier) =>
        identifier.Parent?.AncestorsAndSelf().FirstOrDefault(node => node is MemberDeclarationSyntax)?.Span ?? identifier.Parent?.Span ?? identifier.Span;

    // Types and members get lenses. Fields only when the Toolkit turns them into properties XAML binds to.
    private static (SyntaxNode Declaration, SyntaxToken Identifier)? Declared(SyntaxNode node) => node switch
    {
        ExtensionBlockDeclarationSyntax => null, // It has no name to refer to.
        BaseTypeDeclarationSyntax type => (type, type.Identifier),
        DelegateDeclarationSyntax @delegate => (@delegate, @delegate.Identifier),
        MethodDeclarationSyntax method => (method, method.Identifier),
        ConstructorDeclarationSyntax constructor => (constructor, constructor.Identifier),
        PropertyDeclarationSyntax property => (property, property.Identifier),
        EventDeclarationSyntax @event => (@event, @event.Identifier),
        FieldDeclarationSyntax { Declaration.Variables: [var variable] } field when HasAttribute(field.AttributeLists, "ObservableProperty") => (variable, variable.Identifier),
        _ => null
    };

    private static bool HasAttribute(SyntaxList<AttributeListSyntax> lists, string name) => lists.SelectMany(list => list.Attributes)
        .Any(attribute => attribute.Name.ToString().Split('.')[^1] is var simple && (simple == name || simple == name + "Attribute"));

    /// <summary>The symbol and the members CommunityToolkit.Mvvm generates from it, which XAML binds to instead.</summary>
    private static IEnumerable<ISymbol> Related(ISymbol symbol) => ToolkitMembers.Related(symbol);
}
