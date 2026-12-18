using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.MemberRefactoringKinds;
using Options = WpfStudio.Contracts.MemberRefactoringOptions;

namespace WpfStudio.Workspace;

/// <summary>The solution a member refactoring produced, and what the change review should say about it.</summary>
public sealed record MemberRefactoringEdit(string Title, Solution Solution, IReadOnlyList<string> Warnings);

/// <summary>
/// Refactorings that need choices before they change anything: generate a constructor, Equals and GetHashCode or overrides,
/// extract an interface, and pull members up. Roslyn's own versions ask through internal option services, so these are built
/// on its public API (syntax generation, the simplifier and the formatter). They work on a caret: on a type's header, or on
/// the declaration of one of its members, never inside a body. The caller reviews and version-checks every edit.
/// </summary>
public static partial class CSharpMemberRefactorings
{
    /// <summary>A type the caret is on, and the member whose declaration it is on, if any.</summary>
    private sealed record Site(Document Document, SemanticModel Model, CompilationUnitSyntax Root, TypeDeclarationSyntax Declaration, INamedTypeSymbol Type, ISymbol? Member);

    private static readonly SymbolDisplayFormat ShortFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeName,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    /// <summary>Types as code writes them, fully qualified so the simplifier can shorten them to what the file's usings allow.</summary>
    private static readonly SymbolDisplayFormat CodeFormat = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
        SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>The member refactorings that apply at <paramref name="position"/>, each with its choices; empty when none does.</summary>
    public static async Task<IReadOnlyList<MemberRefactoringOffer>> GetOffersAsync(Document document, int position, CancellationToken token = default)
    {
        if (await FindSiteAsync(document, position, token).ConfigureAwait(false) is not { } site) return [];
        var offers = new List<MemberRefactoringOffer>();
        if (ConstructorOffer(site) is { } constructor) offers.Add(constructor);
        if (EqualityOffer(site) is { } equality) offers.Add(equality);
        if (OverridesOffer(site) is { } overrides) offers.Add(overrides);
        if (ExtractInterfaceOffer(site) is { } extract) offers.Add(extract);
        if (PullUpOffer(site) is { } pullUp) offers.Add(pullUp);
        return offers;
    }

    /// <summary>
    /// Computes the refactoring <paramref name="request"/> chose from the document as it is now. Throws
    /// <see cref="InvalidOperationException"/>, with a sentence for the user, when the choices cannot be carried out.
    /// </summary>
    public static async Task<MemberRefactoringEdit> ApplyAsync(Document document, ApplyMemberRefactoringRequest request, CancellationToken token = default)
    {
        var site = await FindSiteAsync(document, request.Position, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Put the caret on a type's name or on one of its members, then try again.");
        var options = request.Options.ToHashSet(StringComparer.Ordinal);
        var edit = request.Kind switch
        {
            Kinds.Constructor => await GenerateConstructorAsync(site, request.Members, options.Contains(Options.NullChecks), token).ConfigureAwait(false),
            Kinds.Equality => await GenerateEqualityAsync(site, request.Members, options.Contains(Options.Equatable), options.Contains(Options.Operators), token).ConfigureAwait(false),
            Kinds.Overrides => await GenerateOverridesAsync(site, request.Members, token).ConfigureAwait(false),
            Kinds.ExtractInterface => await ExtractInterfaceAsync(site, request.Members, request.Name, options.Contains(Options.NewFile), token).ConfigureAwait(false),
            Kinds.PullUp => await PullUpAsync(site, request.Members, request.Destination, options.Contains(Options.MakeAbstract), token).ConfigureAwait(false),
            _ => throw new InvalidOperationException("This refactoring is not known to this version of WpfStudio.")
        };
        return edit with { Warnings = [.. edit.Warnings, .. await NewErrorsAsync(document.Project.Solution, edit.Solution, token).ConfigureAwait(false)] };
    }

    private static async Task<Site?> FindSiteAsync(Document document, int position, CancellationToken token)
    {
        if (await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not CompilationUnitSyntax root) return null;
        position = Math.Clamp(position, 0, root.FullSpan.End);
        var found = root.FindToken(Math.Min(position, Math.Max(0, root.FullSpan.End - 1)));
        // The caret just after a name, at the end of a line, belongs to the name rather than to what follows it.
        if (position == found.SpanStart && position > 0 && found.GetPreviousToken() is { RawKind: not 0 } previous && previous.Span.End == position) found = previous;
        if (found.Parent is not { } parent) return null;
        if (parent.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault() is not { } declaration) return null;
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (model?.GetDeclaredSymbol(declaration, token) is not { } type) return null;
        // On the header: attributes, modifiers, name, type parameters, base list and constraints, up to the opening brace.
        var headerEnd = declaration.OpenBraceToken.IsMissing || declaration.OpenBraceToken.RawKind == 0 ? declaration.Span.End : declaration.OpenBraceToken.Span.End;
        if (position >= declaration.SpanStart && position <= headerEnd) return new(document, model, root, declaration, type, null);
        // On a member's declaration, outside its body, accessors' bodies and (except for fields) its initializer.
        var member = declaration.Members.FirstOrDefault(candidate => candidate.Span.Contains(position) || candidate.Span.End == position);
        if (member is null or BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) return null;
        if (parent.AncestorsAndSelf().TakeWhile(node => node != member).Any(node => node is BlockSyntax or ArrowExpressionClauseSyntax
            || node is EqualsValueClauseSyntax && member is not FieldDeclarationSyntax and not EventFieldDeclarationSyntax)) return null;
        ISymbol? symbol = member switch
        {
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.FirstOrDefault(variable => variable.Span.Contains(position) || variable.Span.End == position) is { } variable
                ? model.GetDeclaredSymbol(variable, token)
                : field.Declaration.Variables.Count > 0 ? model.GetDeclaredSymbol(field.Declaration.Variables[0], token) : null,
            _ => model.GetDeclaredSymbol(member, token)
        };
        return new(document, model, root, declaration, type, symbol);
    }

    // ------------------------------------------------------------------ Shared pieces

    private static string Id(ISymbol symbol) => DocumentationCommentId.CreateDeclarationId(symbol) ?? symbol.ToDisplayString();

    private static string KindOf(ISymbol symbol) => symbol switch
    {
        IFieldSymbol => "Field",
        IPropertySymbol { IsIndexer: true } => "Indexer",
        IPropertySymbol => "Property",
        IEventSymbol => "Event",
        _ => "Method"
    };

    private static MemberChoice Choice(ISymbol symbol, bool isChecked) =>
        new(Id(symbol), symbol is IPropertySymbol { IsIndexer: true } ? "this[]" : symbol.Name, KindOf(symbol), symbol.ToDisplayString(ShortFormat), isChecked);

    /// <summary>The candidates the request names, in the candidates' order. A name that is no longer there means the document moved on.</summary>
    private static List<T> Chosen<T>(IEnumerable<T> candidates, IReadOnlyList<string> ids) where T : ISymbol
    {
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        var chosen = candidates.Where(candidate => wanted.Contains(Id(candidate))).ToList();
        if (chosen.Count != wanted.Count) throw new InvalidOperationException("Some of the chosen members are no longer there. Open the refactoring again.");
        if (chosen.Count == 0) throw new InvalidOperationException("Choose at least one member.");
        return chosen;
    }

    private static string TypeText(ITypeSymbol type) => type.ToDisplayString(CodeFormat);

    private static bool Annotates(Site site) => site.Model.GetNullableContext(site.Declaration.SpanStart).AnnotationsEnabled();

    /// <summary>The newline the file already uses, for generated text.</summary>
    private static string NewLine(SyntaxNode root) =>
        root.DescendantTrivia().FirstOrDefault(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)).ToString() is { Length: > 0 } newline ? newline : Environment.NewLine;

    private static T Generated<T>(T node) where T : SyntaxNode => node.WithAdditionalAnnotations(Simplifier.Annotation, Formatter.Annotation);

    private static MemberDeclarationSyntax ParseMember(string text) =>
        SyntaxFactory.ParseMemberDeclaration(text) is { } member && !member.ContainsDiagnostics
            ? Generated(member)
            : throw new InvalidOperationException("WpfStudio could not generate valid code for this type. Please report it with the type's declaration.");

    /// <summary>Shortens the generated names to what the usings allow and lays the generated code out as the file's settings say.</summary>
    private static async Task<Document> TidyAsync(Document document, CancellationToken token)
    {
        document = await Simplifier.ReduceAsync(document, Simplifier.Annotation, cancellationToken: token).ConfigureAwait(false);
        return await Formatter.FormatAsync(document, Formatter.Annotation, cancellationToken: token).ConfigureAwait(false);
    }

    private static async Task<Solution> TidyAsync(Solution original, Solution changed, CancellationToken token)
    {
        foreach (var project in changed.GetChanges(original).GetProjectChanges())
            foreach (var id in project.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true).Concat(project.GetAddedDocuments()).ToArray())
                changed = (await TidyAsync(changed.GetDocument(id)!, token).ConfigureAwait(false)).Project.Solution;
        return changed;
    }

    /// <summary>A name that none of <paramref name="taken"/> uses: the name itself, or the name with the first free number after it.</summary>
    private static string Unique(string name, ICollection<string> taken)
    {
        if (!taken.Contains(name)) return name;
        for (var i = 1; ; i++) if (!taken.Contains(name + i)) return name + i;
    }

    private static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    /// <summary>Instance members declared in source, in declaration order across the type's partial declarations.</summary>
    private static IEnumerable<ISymbol> SourceMembers(INamedTypeSymbol type) =>
        type.GetMembers().Where(member => !member.IsImplicitlyDeclared && member.Locations.Any(location => location.IsInSource));

    private static bool IsAutoProperty(IPropertySymbol property) =>
        property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(field => field.IsImplicitlyDeclared && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property));

    private static bool HasInitializer(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).Any(syntax =>
        syntax is VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null });

    /// <summary>
    /// Errors in the changed files that the original did not have, as warnings for the review, so that a choice that does not
    /// compile (a pulled-up member that uses one left behind, say) is visible before it is applied.
    /// </summary>
    private static async Task<IReadOnlyList<string>> NewErrorsAsync(Solution original, Solution changed, CancellationToken token)
    {
        var messages = new List<string>();
        var count = 0;
        foreach (var project in changed.GetChanges(original).GetProjectChanges())
        {
            foreach (var id in project.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true).Concat(project.GetAddedDocuments()))
            {
                var after = await Errors(changed.GetDocument(id)).ConfigureAwait(false);
                var before = (await Errors(original.GetDocument(id)).ConfigureAwait(false)).Select(diagnostic => diagnostic.Id + diagnostic.GetMessage()).ToHashSet(StringComparer.Ordinal);
                foreach (var diagnostic in after.Where(diagnostic => !before.Contains(diagnostic.Id + diagnostic.GetMessage())))
                {
                    count++;
                    if (messages.Count < 3) messages.Add($"{diagnostic.Id}: {diagnostic.GetMessage()}");
                }
            }
        }
        if (count == 0) return [];
        return [$"The result has {count} new {(count == 1 ? "error" : "errors")}. Review it, or cancel and change the choices.", .. messages];

        async Task<IReadOnlyList<Diagnostic>> Errors(Document? document) =>
            document is not null && await document.GetSemanticModelAsync(token).ConfigureAwait(false) is { } model
                ? model.GetDiagnostics(cancellationToken: token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray()
                : [];
    }

    private static TypeDeclarationSyntax InsertMembers(TypeDeclarationSyntax declaration, int index, IEnumerable<MemberDeclarationSyntax> members)
    {
        var list = declaration.Members.InsertRange(Math.Clamp(index, 0, declaration.Members.Count), members);
        if (!declaration.OpenBraceToken.IsMissing && declaration.OpenBraceToken.RawKind != 0) return declaration.WithMembers(list);
        // A record declared without a body gets one; it has no members of its own to reformat.
        return declaration.WithSemicolonToken(default).WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
            .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken)).WithMembers(list).WithAdditionalAnnotations(Formatter.Annotation);
    }
}
