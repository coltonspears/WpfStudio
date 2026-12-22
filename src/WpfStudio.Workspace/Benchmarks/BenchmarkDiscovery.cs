using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Workspace.Benchmarks;

/// <summary>
/// Finds BenchmarkDotNet's benchmarks in a project by their attributes, the way the tests are found: a quick look at the syntax for
/// classes that could have any, then the semantic model for those. A class counts when it, or a class it inherits from source, has
/// [Benchmark] methods. Its [Params], [ParamsSource] and [ParamsAllValues] members, [MemoryDiagnoser] and categories are read with it,
/// and each method's baseline flag, categories and arguments.
/// </summary>
internal static class BenchmarkDiscovery
{
    /// <summary>The benchmark methods a catalog holds at most; the classes beyond are left out and the catalog says so.</summary>
    public const int MaximumMethods = 5000;
    /// <summary>The values of one [Params] member that are listed, and the characters of each.</summary>
    private const int MaximumValues = 20, MaximumValueLength = 60;
    private const string Attributes = "BenchmarkDotNet.Attributes";
    private static readonly HashSet<string> Assemblies = new(StringComparer.OrdinalIgnoreCase) { "BenchmarkDotNet", "BenchmarkDotNet.Annotations" };

    /// <summary>The project's references hold BenchmarkDotNet: its own package, or one that comes with another package or project.</summary>
    public static bool HasBenchmarkDotNet(Project project) => project.MetadataReferences.OfType<PortableExecutableReference>()
        .Any(reference => reference.FilePath is { } path && Assemblies.Contains(Path.GetFileNameWithoutExtension(path)));

    /// <summary>The project file names the BenchmarkDotNet package, though its references may not have it yet (it was never restored).</summary>
    public static bool NamesBenchmarkDotNet(string projectPath)
    {
        try
        {
            return File.Exists(projectPath) && BenchmarkProjectFile.ReferencesPackage(XDocument.Load(projectPath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            return false;
        }
    }

    /// <summary>The project's benchmark classes, the parts of a partial class put together, in the order of their files.</summary>
    public static async Task<IReadOnlyList<BenchmarkClassEntry>> FindAsync(Project project, CancellationToken cancellationToken)
    {
        var path = project.FilePath ?? project.Name;
        var classes = new List<BenchmarkClassEntry>();
        var compilation = default(Compilation);
        foreach (var document in project.Documents.Where(document => document.FilePath is { } file && !ToolkitMembers.IsGeneratedPath(file)))
        {
            if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) continue;
            // A class has benchmarks because a method has an attribute or because a base class does; nothing else needs to be looked at.
            var declarations = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax).OfType<ClassDeclarationSyntax>()
                .Where(type => type.BaseList is not null || type.Members.Any(member => member is MethodDeclarationSyntax { AttributeLists.Count: > 0 })).ToArray();
            if (declarations.Length == 0 || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) continue;
            compilation ??= model.Compilation;
            foreach (var declaration in declarations)
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type || type.IsAbstract || type.IsStatic) continue;
                var methods = Benchmarks(type).ToArray();
                if (methods.Length == 0) continue;
                classes.Add(Entry(path, type, declaration, methods, compilation, cancellationToken));
            }
        }
        // A partial class is found once for each part that has benchmarks or a base list: one entry holds every method once.
        return [.. classes.GroupBy(entry => entry.ClassName, StringComparer.Ordinal).Select(group => group.ToArray()).Select(parts => parts[0] with
        {
            Methods = [.. parts.SelectMany(part => part.Methods).DistinctBy(method => method.Name)],
        })];
    }

    /// <summary>The benchmark methods that run as this type's, those it inherits from source included, without those it overrides.</summary>
    private static IEnumerable<IMethodSymbol> Benchmarks(INamedTypeSymbol type)
    {
        var overridden = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (INamedTypeSymbol? current = type; current is { SpecialType: not SpecialType.System_Object } && current.DeclaringSyntaxReferences.Length > 0; current = current.BaseType)
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.OverriddenMethod is { } replaced) overridden.Add(replaced.OriginalDefinition);
                if (method.MethodKind == MethodKind.Ordinary && !overridden.Contains(method.OriginalDefinition) && Find(method, "BenchmarkAttribute") is not null) yield return method;
            }
    }

    private static BenchmarkClassEntry Entry(string projectPath, INamedTypeSymbol type, ClassDeclarationSyntax declaration, IMethodSymbol[] methods, Compilation compilation, CancellationToken cancellationToken)
    {
        var chain = new List<(string, int)>();
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType) chain.Insert(0, (current.Name, current.Arity));
        var space = type.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : null;
        var place = declaration.Identifier.GetLocation().GetLineSpan();
        var whole = declaration.SyntaxTree.GetLineSpan(declaration.Span, cancellationToken);
        bool memory = Inherited(type).Any(current => Find(current, "MemoryDiagnoserAttribute") is not null)
            || compilation.Assembly.GetAttributes().Any(attribute => Is(attribute.AttributeClass, "MemoryDiagnoserAttribute"));
        var parameters = Inherited(type).SelectMany(current => current.GetMembers()).Where(member => member is IFieldSymbol or IPropertySymbol)
            .Select(Parameter).OfType<BenchmarkParameterEntry>().DistinctBy(parameter => parameter.Name).ToArray();
        var categories = Categories(Inherited(type).SelectMany(current => current.GetAttributes()));
        return new(projectPath, TestMethods.FullName(type), BenchmarkFilter.TypeFilter(space, chain), place.Path, place.StartLinePosition.Line + 1, place.StartLinePosition.Character + 1,
            whole.StartLinePosition.Line + 1, whole.EndLinePosition.Line + 1, [.. methods.Select(method => Method(method, cancellationToken)).DistinctBy(method => method.Name)],
            memory, parameters.Length == 0 ? null : parameters, categories, Problem(type));
    }

    private static BenchmarkMethodEntry Method(IMethodSymbol method, CancellationToken cancellationToken)
    {
        var place = method.Locations[0].GetLineSpan();
        var whole = method.DeclaringSyntaxReferences.Length > 0 && method.DeclaringSyntaxReferences[0] is var reference ? reference.SyntaxTree.GetLineSpan(reference.Span, cancellationToken) : place;
        var benchmark = Find(method, "BenchmarkAttribute")!;
        bool baseline = Named(benchmark, "Baseline") is { Value: true };
        var description = Named(benchmark, "Description")?.Value as string;
        var arguments = method.GetAttributes().Count(attribute => Is(attribute.AttributeClass, "ArgumentsAttribute"));
        var source = Find(method, "ArgumentsSourceAttribute") is { ConstructorArguments: [{ Value: string name }, ..] } ? name : null;
        return new(method.Name, place.Path, place.StartLinePosition.Line + 1, place.StartLinePosition.Character + 1, whole.StartLinePosition.Line + 1, whole.EndLinePosition.Line + 1,
            baseline, string.IsNullOrWhiteSpace(description) ? null : description, Categories(method.GetAttributes()),
            method.Parameters.Length == 0 ? null : [.. method.Parameters.Select(parameter => parameter.Name)], arguments, source);
    }

    /// <summary>A field or property's [Params] values as written, or what [ParamsSource] or [ParamsAllValues] says; null for any other member.</summary>
    private static BenchmarkParameterEntry? Parameter(ISymbol member)
    {
        if (Find(member, "ParamsAttribute") is { } values)
        {
            IEnumerable<string> written = values.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax { ArgumentList: { } list }
                ? list.Arguments.Select(argument => argument.Expression.ToString())
                : values.ConstructorArguments.SelectMany(argument => argument.Kind == TypedConstantKind.Array ? argument.Values : [argument]).Select(value => value.ToCSharpString());
            return new(member.Name, [.. written.Take(MaximumValues).Select(value => value.Length > MaximumValueLength ? value[..MaximumValueLength] + "…" : value)]);
        }
        if (Find(member, "ParamsSourceAttribute") is { } source) return new(member.Name, [], source.ConstructorArguments is [{ Value: string name }, ..] ? name : "a source");
        if (Find(member, "ParamsAllValuesAttribute") is not null) return new(member.Name, [], "all values");
        return null;
    }

    /// <summary>[BenchmarkCategory] names, in order, each once.</summary>
    private static IReadOnlyList<string>? Categories(IEnumerable<AttributeData> attributes)
    {
        var names = attributes.Where(attribute => Is(attribute.AttributeClass, "BenchmarkCategoryAttribute"))
            .SelectMany(attribute => attribute.ConstructorArguments.SelectMany(argument => argument.Kind == TypedConstantKind.Array ? argument.Values : [argument]))
            .Select(value => value.Value as string).OfType<string>().Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        return names.Length == 0 ? null : names;
    }

    /// <summary>Why BenchmarkDotNet would refuse the class, as its validators do; null when nothing is known to be wrong.</summary>
    private static string? Problem(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
            if (current.DeclaredAccessibility != Accessibility.Public) return "BenchmarkDotNet only runs public classes: make " + current.Name + " public.";
        if (type.IsSealed) return "BenchmarkDotNet cannot run a sealed class: remove sealed from " + type.Name + ".";
        if (type.IsGenericType && Find(type, "GenericTypeArgumentsAttribute") is null)
            return "A generic benchmark class runs only with [GenericTypeArguments(typeof(...))], which says what to run it with.";
        return null;
    }

    private static IEnumerable<INamedTypeSymbol> Inherited(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseType) yield return current;
    }

    private static AttributeData? Find(ISymbol symbol, string name) => symbol.GetAttributes().FirstOrDefault(attribute => Is(attribute.AttributeClass, name));

    /// <summary>One of BenchmarkDotNet's attributes, or an attribute a project derived from it.</summary>
    private static bool Is(INamedTypeSymbol? attribute, string name)
    {
        for (var type = attribute; type is not null; type = type.BaseType)
            if (type.Name == name && type.ContainingNamespace?.ToDisplayString() == Attributes) return true;
        return false;
    }

    private static TypedConstant? Named(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(argument => argument.Key == name) is { Key: not null } found ? found.Value : null;
}
