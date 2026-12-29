using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Decompilation;

namespace WpfStudio.Workspace;

/// <summary>
/// Go to definition into framework and package code. A type or member declared in an assembly has no source, so its top-level
/// type is decompiled from the assembly the project references (its implementation, when the reference is a reference assembly)
/// into a cached read-only file. Inside such a file, a name leads on to the next decompiled file, or to source when the solution
/// has it, resolved against the references of the project the navigation started from.
/// </summary>
public sealed partial class WorkspaceEngine
{
    private DecompiledSourceCache? _decompiledSources;

    /// <summary>Where decompiled files are kept; tests give their own folder.</summary>
    internal DecompiledSourceCache DecompiledSources
    {
        get => LazyInitializer.EnsureInitialized(ref _decompiledSources, static () => new DecompiledSourceCache(DecompiledSourceCache.DefaultRoot));
        set => _decompiledSources = value;
    }

    public async Task<DecompiledSourceResult> GetDecompiledSourceAsync(DecompiledSourceRequest request, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(request.Path);
        if (DecompiledSources.Contains(path)) return await FromDecompiledFileAsync(path, request, cancellationToken).ConfigureAwait(false);
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = await GetNavigationDocumentAsync(path, request.Version, cancellationToken).ConfigureAwait(false);
        var found = await SymbolFinder.FindSymbolAtPositionAsync(document, request.Position, cancellationToken).ConfigureAwait(false);
        if (request.OfType)
        {
            found = found is null ? null : TypeBehind(found);
            if (found is null) return new([], "Place the caret on a variable, a member or a type to go to its type.");
            if (found is ITypeSymbol { SpecialType: SpecialType.System_Void }) return new([], "This method returns nothing, so there is no type to go to.");
        }
        if (found is null or IErrorTypeSymbol) return new([], "Place the caret on a type or member to go to its definition.");
        if (DecompilationTarget(found) is not { } symbol)
            return new([], $"{found.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)} is not a type or member, so there is nothing to decompile.");
        var solution = document.Project.Solution;
        if (await SymbolFinder.FindSourceDefinitionAsync(symbol, solution, cancellationToken).ConfigureAwait(false) is { } source && source.Locations.Any(location => location.IsInSource))
            return new(await ToLocationsAsync(solution, [source], cancellationToken).ConfigureAwait(false));
        var display = symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
        var compilation = await document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        if (symbol.ContainingAssembly is not { } assembly || compilation?.GetMetadataReference(assembly) is not PortableExecutableReference { FilePath: { Length: > 0 } assemblyPath })
            return new([], $"{display} is not declared in an assembly file that can be decompiled.");
        return await DecompileAsync(assemblyPath, TopLevelTypeName(symbol), DocumentationCommentId.CreateDeclarationId(symbol), document.Project.FilePath,
            SearchDirectories(document.Project), request.Decompile, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Go to definition inside a decompiled file: the name at the position as the decompiler recorded it.</summary>
    private async Task<DecompiledSourceResult> FromDecompiledFileAsync(string path, DecompiledSourceRequest request, CancellationToken cancellationToken)
    {
        if (DecompiledSources.TryRead(path) is not { } file)
            return new([], "This decompiled file is no longer in the cache. Go to the definition again from your own code.");
        if (SymbolAt(file, request.Position) is not { } used)
            return new([], "Place the caret on the name of a type or member. Locals and parameters of decompiled code are not followed.");
        if (string.Equals(used.TypeName, file.Index.TypeName, StringComparison.Ordinal) && SamePath(used.AssemblyPath, file.Index.AssemblyPath)
            && file.Index.Declarations.TryGetValue(used.Id, out var here))
            return new([Location(file, here)]);
        Project? project = null;
        lock (_gate)
            if (CurrentSolution is { } current && file.Index.ProjectPath is { } projectPath)
                project = current.Projects.FirstOrDefault(candidate => SamePath(candidate.FilePath, projectPath));
        if (project is not null && await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is { } compilation
            && DocumentationCommentId.GetFirstSymbolForDeclarationId(used.Id, compilation) is { } symbol
            && await SymbolFinder.FindSourceDefinitionAsync(symbol, project.Solution, cancellationToken).ConfigureAwait(false) is { } source && source.Locations.Any(location => location.IsInSource))
            return new(await ToLocationsAsync(project.Solution, [source], cancellationToken).ConfigureAwait(false));
        IEnumerable<string> search = project is null ? [Path.GetDirectoryName(file.Index.AssemblyPath)!] : SearchDirectories(project);
        return await DecompileAsync(used.AssemblyPath, used.TypeName, used.Id, project?.FilePath ?? file.Index.ProjectPath, search, request.Decompile, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DecompiledSourceResult> DecompileAsync(string assemblyPath, string typeName, string? memberId, string? projectPath, IEnumerable<string> searchDirectories,
        bool decompile, CancellationToken cancellationToken)
    {
        var directories = searchDirectories.ToArray();
        var cache = DecompiledSources;
        var source = await Task.Run(() => TypeDecompiler.Locate(assemblyPath, typeName, directories), cancellationToken).ConfigureAwait(false);
        if (source is null) return new([], $"{Display(typeName)} was not found in {Path.GetFileName(assemblyPath)} or the assemblies it forwards to.");
        if (cache.TryGet(source) is { } cached)
        {
            cache.SetProject(cached, projectPath);
            return new([Location(cached, cached.OffsetOf(memberId))], Note(cached));
        }
        if (!decompile) return new([], null, Display(typeName), Pending: true);
        var file = await cache.GetOrCreateAsync(source, projectPath, directories, cancellationToken).ConfigureAwait(false);
        return new([Location(file, file.OffsetOf(memberId))], Note(file));
    }

    private static string? Note(DecompiledFile file) => file.Index.BodiesAvailable ? null
        : $"Only a reference assembly of {file.Index.AssemblyName} was found, so the decompiled code has no method bodies.";

    /// <summary>
    /// The type of a variable or member as its reader means it: of an array, a list or a task, the one inside when that is the
    /// solution's own. Null for what has no type.
    /// </summary>
    private static ITypeSymbol? TypeBehind(ISymbol symbol)
    {
        var type = symbol switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            IEventSymbol @event => @event.Type,
            IDiscardSymbol discard => discard.Type,
            IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor } constructor => constructor.ContainingType,
            IMethodSymbol method => method.ReturnType,
            IAliasSymbol { Target: ITypeSymbol target } => target,
            ITypeSymbol itself => itself,
            _ => null,
        };
        return type is null ? null : Inside(type) ?? type;

        static ITypeSymbol? Inside(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => Inside(array.ElementType) ?? array.ElementType,
            ITypeParameterSymbol parameter => parameter.ConstraintTypes.Select(Inside).FirstOrDefault(found => found is not null),
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable => Inside(nullable.TypeArguments[0]) ?? nullable.TypeArguments[0],
            INamedTypeSymbol { IsAnonymousType: false, IsTupleType: false } named when named.Locations.Any(location => location.IsInSource) => named,
            INamedTypeSymbol named => named.TypeArguments.Select(Inside).FirstOrDefault(found => found is not null),
            _ => null,
        };
    }

    /// <summary>The definition a symbol stands for, as declared: not an instance of a generic, an extension call's reduced form or an accessor.</summary>
    internal static ISymbol? DecompilationTarget(ISymbol symbol)
    {
        if (symbol is IAliasSymbol alias) symbol = alias.Target;
        if (symbol is IMethodSymbol { ReducedFrom: { } extension }) symbol = extension;
        if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor) symbol = accessor.AssociatedSymbol!;
        while (symbol is IArrayTypeSymbol or IPointerTypeSymbol)
            symbol = symbol is IArrayTypeSymbol array ? array.ElementType : ((IPointerTypeSymbol)symbol).PointedAtType;
        symbol = symbol.OriginalDefinition;
        return symbol switch
        {
            INamedTypeSymbol { IsTupleType: true } tuple => tuple.TupleUnderlyingType?.OriginalDefinition ?? tuple.OriginalDefinition,
            INamedTypeSymbol { IsAnonymousType: false } type => type,
            IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction } => null,
            IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol when symbol.ContainingType is { IsAnonymousType: false } => symbol,
            _ => null
        };
    }

    /// <summary>The reflection name of the outermost type around a symbol, such as <c>System.Collections.Generic.List`1</c>.</summary>
    internal static string TopLevelTypeName(ISymbol symbol)
    {
        var type = symbol as INamedTypeSymbol ?? symbol.ContainingType!;
        while (type.ContainingType is { } outer) type = outer;
        return type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + type.MetadataName : type.MetadataName;
    }

    /// <summary>The folders of a project's references, where the decompiler looks for the assemblies a decompiled one uses.</summary>
    private static IEnumerable<string> SearchDirectories(Project project) =>
        project.MetadataReferences.OfType<PortableExecutableReference>().Select(reference => Path.GetDirectoryName(reference.FilePath)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    private static DecompiledSymbol? SymbolAt(DecompiledFile file, int position)
    {
        var references = file.Index.References;
        for (int i = 0; i + 2 < references.Count; i += 3)
            if (references[i] <= position && position <= references[i] + references[i + 1] && references[i + 2] < file.Index.Symbols.Count)
                return file.Index.Symbols[references[i + 2]];
        return null;
    }

    private static SourceLocation Location(DecompiledFile file, int offset)
    {
        var text = file.Text;
        offset = Math.Clamp(offset, 0, text.Length);
        int lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        int lineEnd = text.IndexOf('\n', offset);
        if (lineEnd < 0) lineEnd = text.Length;
        int length = 0;
        while (offset + length < text.Length && (char.IsLetterOrDigit(text[offset + length]) || text[offset + length] == '_')) length++;
        return new SourceLocation(file.Path, offset, length, text.AsSpan(0, offset).Count('\n') + 1, offset - lineStart + 1, Display(file.Index.TypeName) + " [decompiled]",
            LineText: text[lineStart..lineEnd].TrimEnd('\r'));
    }

    /// <summary>A reflection name as people read it: <c>System.Collections.Generic.List</c> for <c>List`1</c>, nested types with a dot.</summary>
    internal static string Display(string typeName)
    {
        var builder = new System.Text.StringBuilder(typeName.Length);
        for (int i = 0; i < typeName.Length; i++)
        {
            if (typeName[i] == '`') { while (i + 1 < typeName.Length && char.IsDigit(typeName[i + 1])) i++; continue; }
            builder.Append(typeName[i] == '+' ? '.' : typeName[i]);
        }
        return builder.ToString();
    }

    private static bool SamePath(string? left, string? right) =>
        left is not null && right is not null && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}
