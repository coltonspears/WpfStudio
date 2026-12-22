using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.MemberRefactoringKinds;
using Options = WpfStudio.Contracts.MemberRefactoringOptions;

namespace WpfStudio.Workspace;

/// <summary>Extract interface and pull members up.</summary>
public static partial class CSharpMemberRefactorings
{
    // ------------------------------------------------------------------ Extract interface

    /// <summary>Public instance methods, properties, indexers and events: what an interface can declare for this type to implement.</summary>
    private static IEnumerable<ISymbol> InterfaceCandidates(INamedTypeSymbol type) => SourceMembers(type).Where(IsInterfaceMember);

    private static bool IsInterfaceMember(ISymbol member) => member is { DeclaredAccessibility: Accessibility.Public, IsStatic: false }
        && member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol
        && (member.CanBeReferencedByName || member is IPropertySymbol { IsIndexer: true });

    private static string SuggestInterfaceName(Site site)
    {
        var taken = site.Type.ContainingNamespace.GetTypeMembers().Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        var folder = site.Document.FilePath is { } path ? Path.GetDirectoryName(path) : null;
        var name = "I" + site.Type.Name;
        if (!taken.Contains(name) && !FileTaken(site, folder, name)) return name;
        for (var i = 2; ; i++) if (!taken.Contains(name + i) && !FileTaken(site, folder, name + i)) return name + i;
    }

    private static bool FileTaken(Site site, string? folder, string name) =>
        folder is not null && (File.Exists(Path.Combine(folder, name + ".cs"))
            || site.Document.Project.Documents.Any(document => string.Equals(document.FilePath, Path.Combine(folder, name + ".cs"), StringComparison.OrdinalIgnoreCase)));

    private static MemberRefactoringOffer? ExtractInterfaceOffer(Site site)
    {
        var type = site.Type;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsStatic) return null;
        var candidates = InterfaceCandidates(type).ToArray();
        if (candidates.Length == 0) return null;
        var canWriteFile = site.Document.FilePath is not null;
        return new(Kinds.ExtractInterface, "Extract interface…", type.Name, [.. candidates.Select(candidate => Choice(candidate, true))],
            canWriteFile ? [new(Options.NewFile, "Put it in a new file beside this one", true, "Off: the interface goes into this file, above the type")] : [],
            SuggestedName: SuggestInterfaceName(site), Note: $"{type.Name} gains the interface in its base list.");
    }

    private static async Task<MemberRefactoringEdit> ExtractInterfaceAsync(Site site, IReadOnlyList<string> ids, string? name, bool newFile, CancellationToken token)
    {
        var type = site.Type;
        if (ExtractInterfaceOffer(site) is not { } offer) throw new InvalidOperationException($"{type.Name} has no public members to put in an interface.");
        var chosen = Chosen(InterfaceCandidates(type), ids);
        name = (name ?? "").Trim();
        if (!SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) throw new InvalidOperationException("Type a valid C# name for the interface, such as " + offer.SuggestedName + ".");
        var @namespace = type.ContainingNamespace;
        if (@namespace.GetTypeMembers(name).Any(existing => existing.Arity == type.Arity))
            throw new InvalidOperationException($"{(@namespace.IsGlobalNamespace ? "The global namespace" : @namespace.ToDisplayString())} already has a type named {name}. Choose another name.");
        newFile &= site.Document.FilePath is not null;
        var folder = site.Document.FilePath is { } own ? Path.GetDirectoryName(own) : null;
        if (newFile && FileTaken(site, folder, name)) throw new InvalidOperationException($"{name}.cs already exists in this folder. Choose another name, or put the interface in this file.");

        var generator = SyntaxGenerator.GetGenerator(site.Document);
        var declaration = InterfaceDeclaration(generator, name, type, chosen);
        var reference = type.TypeParameters.Length == 0 ? SyntaxFactory.IdentifierName(name)
            : (TypeSyntax)SyntaxFactory.GenericName(SyntaxFactory.Identifier(name), SyntaxFactory.TypeArgumentList(SyntaxFactory.SeparatedList<TypeSyntax>(type.TypeParameters.Select(parameter => SyntaxFactory.IdentifierName(parameter.Name)))));
        var implementing = (TypeDeclarationSyntax)generator.AddInterfaceType(site.Declaration, reference);
        if (implementing.BaseList is { } baseList) implementing = implementing.WithBaseList(baseList.WithAdditionalAnnotations(Formatter.Annotation));
        var newline = NewLine(site.Root);
        var solution = site.Document.Project.Solution;
        DocumentId? created = null;
        if (newFile)
        {
            var root = site.Document.WithSyntaxRoot(site.Root.ReplaceNode(site.Declaration, implementing));
            solution = root.Project.Solution;
            // The new file starts with the usings of this one and the same namespace; the usings it does not need are removed below.
            var usings = string.Concat(site.Root.Usings.Where(@using => @using.GlobalKeyword.IsKind(SyntaxKind.None)).Select(@using => @using.WithoutTrivia().ToFullString() + newline));
            var fileScoped = site.Root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().Any();
            var body = declaration.NormalizeWhitespace(eol: newline).ToFullString();
            var text = @namespace.IsGlobalNamespace ? usings + (usings.Length > 0 ? newline : "") + body + newline
                : fileScoped ? $"{usings}{(usings.Length > 0 ? newline : "")}namespace {@namespace.ToDisplayString()};{newline}{newline}{body}{newline}"
                : $"{usings}{(usings.Length > 0 ? newline : "")}namespace {@namespace.ToDisplayString()}{newline}{{{newline}{body}{newline}}}{newline}";
            created = DocumentId.CreateNewId(site.Document.Project.Id);
            solution = solution.AddDocument(created, name + ".cs", SourceText.From(text, System.Text.Encoding.UTF8), site.Document.Folders, Path.Combine(folder!, name + ".cs"));
            var added = solution.GetDocument(created)!;
            var addedRoot = (await added.GetSyntaxRootAsync(token).ConfigureAwait(false))!;
            added = added.WithSyntaxRoot(addedRoot.WithAdditionalAnnotations(Simplifier.Annotation));
            added = await Simplifier.ReduceAsync(added, Simplifier.Annotation, cancellationToken: token).ConfigureAwait(false);
            added = await Formatter.FormatAsync(added, cancellationToken: token).ConfigureAwait(false);
            added = await RemoveUnusedUsingsAsync(added, token).ConfigureAwait(false);
            solution = added.Project.Solution;
        }
        else
        {
            // Above the outermost type that holds this one, in the same namespace. The interface goes in first: for a top-level type the
            // outermost type is the declaration itself, and replacing it drops the annotation that tracks it.
            var outermost = site.Declaration.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Last();
            var root = site.Root.TrackNodes(outermost, site.Declaration);
            root = root.InsertNodesBefore(root.GetCurrentNode(outermost)!, [Generated(declaration).WithTrailingTrivia(SyntaxFactory.EndOfLine(newline), SyntaxFactory.EndOfLine(newline))]);
            root = root.ReplaceNode(root.GetCurrentNode(site.Declaration)!, implementing);
            solution = (await TidyAsync(site.Document.WithSyntaxRoot(root), token).ConfigureAwait(false)).Project.Solution;
        }
        if (created is null) return new($"Extract interface {name}", solution, []);
        solution = await TidyAsync(site.Document.Project.Solution, solution, token).ConfigureAwait(false);
        return new($"Extract interface {name}", solution, []);
    }

    /// <summary>The interface: the chosen members as declarations without bodies, and the type's type parameters with their constraints.</summary>
    private static InterfaceDeclarationSyntax InterfaceDeclaration(SyntaxGenerator generator, string name, INamedTypeSymbol type, IEnumerable<ISymbol> members)
    {
        var accessibility = IsPublicOutside(type) ? Accessibility.Public : Accessibility.Internal;
        var declaration = (InterfaceDeclarationSyntax)generator.InterfaceDeclaration(name, type.TypeParameters.Select(parameter => parameter.Name), accessibility,
            members: members.Select(member => InterfaceMember(generator, member)));
        var constraints = type.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).OfType<TypeDeclarationSyntax>()
            .Select(syntax => syntax.ConstraintClauses).FirstOrDefault(clauses => clauses.Count > 0);
        return constraints.Count > 0 ? declaration.WithConstraintClauses(SyntaxFactory.List(constraints.Select(clause => clause.WithoutTrivia()))) : declaration;
    }

    private static bool IsPublicOutside(INamedTypeSymbol type)
    {
        for (ISymbol? current = type; current is INamedTypeSymbol named; current = named.ContainingType)
            if (named.DeclaredAccessibility != Accessibility.Public) return false;
        return true;
    }

    /// <summary>An interface member for <paramref name="member"/>: what callers of the type can use, without a body.</summary>
    private static SyntaxNode InterfaceMember(SyntaxGenerator generator, ISymbol member)
    {
        bool Public(IMethodSymbol? accessor) => accessor is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false };
        switch (member)
        {
            case IMethodSymbol method:
                // The interface declaration (or the generator's AddMembers on one) turns this into a member without a body.
                return ((MethodDeclarationSyntax)generator.MethodDeclaration(method)).WithConstraintClauses(
                    SyntaxFactory.List(method.TypeParameters.Length == 0 ? [] : method.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).OfType<MethodDeclarationSyntax>()
                        .Select(syntax => syntax.ConstraintClauses).FirstOrDefault(clauses => clauses.Count > 0).Select(clause => clause.WithoutTrivia())));
            case IPropertySymbol property:
            {
                var modifiers = DeclarationModifiers.None.WithIsReadOnly(!Public(property.SetMethod)).WithIsWriteOnly(!Public(property.GetMethod));
                var type = generator.TypeExpression(property.Type);
                return property.IsIndexer
                    ? generator.IndexerDeclaration(property.Parameters.Select(parameter => generator.ParameterDeclaration(parameter)), type, Accessibility.NotApplicable, modifiers)
                    : generator.PropertyDeclaration(Escape(property.Name), type, Accessibility.NotApplicable, modifiers);
            }
            case IEventSymbol @event:
                return generator.EventDeclaration(Escape(@event.Name), generator.TypeExpression(@event.Type));
            default:
                throw new InvalidOperationException($"{member.Name} cannot be declared in an interface.");
        }
    }

    /// <summary>Removes the usings a new file copied from its source and does not need.</summary>
    private static async Task<Document> RemoveUnusedUsingsAsync(Document document, CancellationToken token)
    {
        if (await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not CompilationUnitSyntax root
            || await document.GetSemanticModelAsync(token).ConfigureAwait(false) is not { } model) return document;
        var unused = model.GetDiagnostics(cancellationToken: token).Where(diagnostic => diagnostic.Id is "CS8019" or "CS0105").Select(diagnostic => diagnostic.Location.SourceSpan).ToArray();
        var remove = root.Usings.Where(@using => unused.Any(span => @using.Span.Contains(span))).ToArray();
        return remove.Length == 0 ? document : document.WithSyntaxRoot(root.RemoveNodes(remove, SyntaxRemoveOptions.KeepNoTrivia)!);
    }

    // ------------------------------------------------------------------ Pull members up

    /// <summary>Base classes and interfaces of the type that are declared in this solution's source, nearest first.</summary>
    private static IReadOnlyList<INamedTypeSymbol> PullUpDestinations(Site site)
    {
        var solution = site.Document.Project.Solution;
        bool InSolution(INamedTypeSymbol candidate) => candidate.DeclaringSyntaxReferences.Any(reference => solution.GetDocument(reference.SyntaxTree) is { FilePath: { } path } && !path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) && !GeneratedPaths.IsIntermediate(path));
        var destinations = new List<INamedTypeSymbol>();
        for (var current = site.Type.BaseType; current is not null && current.SpecialType == SpecialType.None; current = current.BaseType)
            if (InSolution(current)) destinations.Add(current);
        destinations.AddRange(site.Type.AllInterfaces.Where(InSolution));
        return destinations;
    }

    private static IEnumerable<ISymbol> PullUpCandidates(INamedTypeSymbol type) => SourceMembers(type).Where(member => member switch
    {
        IFieldSymbol field => field.CanBeReferencedByName,
        IMethodSymbol method => method.MethodKind == MethodKind.Ordinary && !method.IsOverride && method.ExplicitInterfaceImplementations.IsEmpty,
        IPropertySymbol property => !property.IsOverride && property.ExplicitInterfaceImplementations.IsEmpty && (property.CanBeReferencedByName || property.IsIndexer),
        IEventSymbol @event => !@event.IsOverride && @event.ExplicitInterfaceImplementations.IsEmpty,
        _ => false
    });

    private static MemberRefactoringOffer? PullUpOffer(Site site)
    {
        var type = site.Type;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return null;
        var destinations = PullUpDestinations(site);
        var candidates = PullUpCandidates(type).ToArray();
        if (destinations.Count == 0 || candidates.Length == 0) return null;
        var solution = site.Document.Project.Solution;
        return new(Kinds.PullUp, "Pull members up…", type.Name,
            [.. candidates.Select(candidate => Choice(candidate, SymbolEqualityComparer.Default.Equals(candidate, site.Member)))],
            destinations.Any(destination => destination.TypeKind == TypeKind.Class)
                ? [new(Options.MakeAbstract, "Make them abstract in a base class", false, "The base class declares them abstract and becomes abstract; this type overrides them")] : [],
            Destinations: [.. destinations.Select(destination => new MemberDestination(Id(destination), destination.ToDisplayString(ShortFormat),
                destination.TypeKind == TypeKind.Interface ? "Interface" : "Class",
                destination.DeclaringSyntaxReferences.Select(reference => solution.GetDocument(reference.SyntaxTree)?.FilePath).FirstOrDefault(path => path is not null)))],
            Note: "To an interface, public methods, properties, indexers and events are declared there and stay implemented here.");
    }

    private static async Task<MemberRefactoringEdit> PullUpAsync(Site site, IReadOnlyList<string> ids, string? destinationId, bool makeAbstract, CancellationToken token)
    {
        var type = site.Type;
        var destination = PullUpDestinations(site).FirstOrDefault(candidate => Id(candidate) == destinationId)
            ?? throw new InvalidOperationException("Choose a base class or interface to pull the members up to.");
        var chosen = Chosen(PullUpCandidates(type), ids);
        var solution = site.Document.Project.Solution;
        var target = destination.DeclaringSyntaxReferences.Select(reference => (Reference: reference, Document: solution.GetDocument(reference.SyntaxTree)))
            .FirstOrDefault(pair => pair.Document is not null && pair.Reference.GetSyntax(token) is TypeDeclarationSyntax);
        if (target.Document is null) throw new InvalidOperationException($"{destination.Name} is not declared in a file of this solution.");
        foreach (var member in chosen)
            if (destination.GetMembers(member.Name).Any(existing => existing.Kind == member.Kind && (member is not IMethodSymbol method || existing is IMethodSymbol other
                && other.Parameters.Select(parameter => parameter.Type).SequenceEqual(method.Parameters.Select(parameter => parameter.Type), SymbolEqualityComparer.Default))))
                throw new InvalidOperationException($"{destination.Name} already has {member.Name}. Leave it out, or rename one of them first.");
        var warnings = new List<string>();
        var editor = new SolutionEditor(solution);
        var targetEditor = await editor.GetDocumentEditorAsync(target.Document.Id, token).ConfigureAwait(false);
        var targetDeclaration = (TypeDeclarationSyntax)await target.Reference.GetSyntaxAsync(token).ConfigureAwait(false);
        var generator = targetEditor.Generator;
        var imports = new HashSet<string>(StringComparer.Ordinal);
        var newline = NewLine(site.Root);

        if (destination.TypeKind == TypeKind.Interface)
        {
            if (chosen.FirstOrDefault(member => !IsInterfaceMember(member)) is { } refused)
                throw new InvalidOperationException($"{refused.Name} cannot move to an interface: only public instance methods, properties, indexers and events can. Leave it out, or choose a base class.");
            foreach (var member in chosen) targetEditor.AddMember(targetDeclaration, Generated(InterfaceMember(generator, member)));
            var others = (await SymbolFinder.FindImplementationsAsync(destination, solution, cancellationToken: token).ConfigureAwait(false)).OfType<INamedTypeSymbol>()
                .Where(implementation => !InheritsFrom(implementation, type)).ToArray();
            if (others.Length > 0)
                warnings.Add($"{string.Join(", ", others.Take(3).Select(other => other.Name))}{(others.Length > 3 ? $" and {others.Length - 3} more" : "")} also implement {destination.Name} and must now implement what moved.");
        }
        else
        {
            makeAbstract &= chosen.Any(member => member is IMethodSymbol or IPropertySymbol && !member.IsStatic);
            if (makeAbstract && !destination.IsAbstract)
            {
                targetEditor.SetModifiers(targetDeclaration, DeclarationModifiers.From(destination).WithIsAbstract(true));
                warnings.Add($"{destination.Name} becomes abstract; code that creates it with new no longer compiles.");
            }
            foreach (var member in chosen)
            {
                // A member of a partial type can be declared in another file than the caret's.
                var reference = member.DeclaringSyntaxReferences[0];
                var syntax = await reference.GetSyntaxAsync(token).ConfigureAwait(false);
                var sourceEditor = await editor.GetDocumentEditorAsync(solution.GetDocument(reference.SyntaxTree)!.Id, token).ConfigureAwait(false);
                if (syntax is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax field } fieldDeclaration } declarator)
                {
                    // One variable of several moves on its own; a whole declaration moves with its attributes and comments.
                    var moved = fieldDeclaration.Variables.Count == 1 ? field : field.WithDeclaration(fieldDeclaration.WithVariables(SyntaxFactory.SingletonSeparatedList(declarator)));
                    targetEditor.AddMember(targetDeclaration, Lifted(moved, generator));
                    if (fieldDeclaration.Variables.Count == 1) sourceEditor.RemoveNode(field); else sourceEditor.RemoveNode(declarator);
                    Imports(moved, sourceEditor);
                    continue;
                }
                if (syntax is not MemberDeclarationSyntax declaration) throw new InvalidOperationException($"{member.Name} cannot be moved.");
                Imports(declaration, sourceEditor);
                if (makeAbstract && member is IMethodSymbol or IPropertySymbol && !member.IsStatic)
                {
                    var @abstract = generator.WithModifiers(AbstractDeclaration(generator, member), DeclarationModifiers.Abstract);
                    targetEditor.AddMember(targetDeclaration, Generated(generator.WithAccessibility(@abstract, Lifted(member.DeclaredAccessibility))));
                    var overriding = generator.WithModifiers(declaration, generator.GetModifiers(declaration).WithIsVirtual(false).WithIsNew(false).WithIsOverride(true));
                    sourceEditor.ReplaceNode(declaration, generator.WithAccessibility(overriding, Lifted(member.DeclaredAccessibility)));
                }
                else
                {
                    targetEditor.AddMember(targetDeclaration, Lifted(declaration, generator));
                    sourceEditor.RemoveNode(declaration);
                }
            }
            AddImports();
        }
        var changed = editor.GetChangedSolution();
        changed = await TidyAsync(solution, changed, token).ConfigureAwait(false);
        var title = chosen.Count == 1 ? $"Pull {chosen[0].Name} up to {destination.Name}" : $"Pull {chosen.Count} members up to {destination.Name}";
        return new(title, changed, warnings);

        void Imports(SyntaxNode moved, DocumentEditor source)
        {
            // Namespaces the member's file imports by name for the moved code; the destination file gets the ones it lacks.
            if (source.OriginalRoot is not CompilationUnitSyntax root) return;
            var imported = root.Usings.Where(@using => @using.Alias is null && @using.StaticKeyword.IsKind(SyntaxKind.None) && @using.GlobalKeyword.IsKind(SyntaxKind.None))
                .Select(@using => @using.Name?.ToString()).OfType<string>().ToHashSet(StringComparer.Ordinal);
            foreach (var name in moved.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
            {
                var symbol = source.SemanticModel.GetSymbolInfo(name, token).Symbol;
                var @namespace = symbol switch
                {
                    INamedTypeSymbol named => named.ContainingNamespace,
                    IMethodSymbol { IsExtensionMethod: true } extension => extension.ContainingType.ContainingNamespace,
                    _ => null
                };
                if (@namespace is { IsGlobalNamespace: false } && imported.Contains(@namespace.ToDisplayString())) imports.Add(@namespace.ToDisplayString());
            }
        }

        void AddImports()
        {
            if (targetEditor.OriginalRoot is not CompilationUnitSyntax targetRoot) return;
            var present = targetRoot.Usings.Select(@using => @using.Name?.ToString()).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var own = destination.ContainingNamespace.IsGlobalNamespace ? "" : destination.ContainingNamespace.ToDisplayString();
            // Only what this file imports by name, and not the destination's own namespace or one that holds it.
            var missing = imports.Where(@namespace => !present.Contains(@namespace) && own != @namespace && !own.StartsWith(@namespace + ".", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(@namespace => SyntaxFactory.ParseCompilationUnit($"using {@namespace};{newline}").Usings[0]).ToArray();
            if (missing.Length > 0) targetEditor.ReplaceNode(targetRoot, (current, _) => ((CompilationUnitSyntax)current).AddUsings(missing));
        }
    }

    private static bool InheritsFrom(INamedTypeSymbol candidate, INamedTypeSymbol type)
    {
        for (var current = candidate; current is not null; current = current.BaseType)
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, type.OriginalDefinition)) return true;
        return false;
    }

    /// <summary>A private member a base class receives becomes protected, so this type can still use it.</summary>
    private static Accessibility Lifted(Accessibility accessibility) => accessibility == Accessibility.Private ? Accessibility.Protected : accessibility;

    private static SyntaxNode Lifted(SyntaxNode declaration, SyntaxGenerator generator)
    {
        var accessibility = generator.GetAccessibility(declaration);
        var lifted = accessibility is Accessibility.Private or Accessibility.NotApplicable ? generator.WithAccessibility(declaration, Accessibility.Protected) : declaration;
        return lifted.WithAdditionalAnnotations(Formatter.Annotation);
    }

    /// <summary>An abstract declaration of a method or property: its signature without a body.</summary>
    private static SyntaxNode AbstractDeclaration(SyntaxGenerator generator, ISymbol member) => member switch
    {
        IMethodSymbol method => ((MethodDeclarationSyntax)generator.MethodDeclaration(method)).WithConstraintClauses(default).WithBody(null).WithExpressionBody(null)
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)),
        IPropertySymbol { IsIndexer: true } indexer => generator.IndexerDeclaration(indexer.Parameters.Select(parameter => generator.ParameterDeclaration(parameter)), generator.TypeExpression(indexer.Type),
            Accessibility.NotApplicable, DeclarationModifiers.None.WithIsReadOnly(indexer.SetMethod is null).WithIsWriteOnly(indexer.GetMethod is null)),
        IPropertySymbol property => generator.PropertyDeclaration(Escape(property.Name), generator.TypeExpression(property.Type), Accessibility.NotApplicable,
            DeclarationModifiers.None.WithIsReadOnly(property.SetMethod is null).WithIsWriteOnly(property.GetMethod is null)),
        _ => throw new InvalidOperationException($"{member.Name} cannot be made abstract.")
    };
}
