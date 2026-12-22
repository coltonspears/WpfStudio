using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Testing;

/// <summary>
/// Works out which tests a set of changed files can affect, cheaply and without building anything.
/// <list type="bullet">
/// <item>A test declared in a changed file is affected.</item>
/// <item>A change that is not to C# source the solution holds — XAML, a resource, the project file, a deleted or excluded file, a file that
/// declares no type such as global usings — is a change to its project: every test of every test project that references it, directly or
/// through others, is affected.</item>
/// <item>A change to C# source is narrowed by use. The types it declares are changed; so is every type, in the projects that depend on
/// it, whose declaration uses a changed type, and so on. A test is affected when its own body uses a changed type, or when its class
/// does anywhere outside its tests: in a field, a helper, its constructor or the class it inherits.</item>
/// </list>
/// What reflection, dependency injection by interface, or a string finds at run time is not seen. The search reads at most a budget of
/// source files; past it, every test of each test project that depends on a change is affected instead, and the result says so.
/// </summary>
internal static class AffectedTests
{
    public static async Task<AffectedTestsResult> FindAsync(Solution solution, IReadOnlyList<TestMethodEntry> tests, IReadOnlyList<string> changedPaths, int budget,
        CancellationToken cancellationToken)
    {
        var projects = solution.Projects.Where(project => project.FilePath is not null && project.Language == LanguageNames.CSharp).ToArray();
        var testProjects = tests.Select(test => test.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A project that targets several frameworks is loaded once for each, under one file.
        var sources = new Dictionary<string, List<Document>>(StringComparer.OrdinalIgnoreCase);
        var others = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
        {
            foreach (var document in project.Documents) if (document.FilePath is { } file) Add(sources, file, document);
            foreach (var document in project.AdditionalDocuments) if (document.FilePath is { } file) Add(others, file, project.FilePath!);
        }

        var changedSources = new List<Document>();
        var changedProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ignored = new List<string>();
        foreach (var changed in changedPaths.Select(Full).Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sources.TryGetValue(changed, out var documents))
            {
                changedSources.AddRange(documents);
                changedFiles.Add(changed);
                continue;
            }
            var owners = others.TryGetValue(changed, out var listed) ? listed.ToArray() : Owners(projects, changed);
            if (owners.Length == 0)
            {
                ignored.Add(changed);
                continue;
            }
            changedProjects.UnionWith(owners);
            changedFiles.Add(changed);
        }

        // Source that declares no type changes what every file of its project means.
        var changedTypes = new List<INamedTypeSymbol>();
        var sourceProjects = new HashSet<ProjectId>();
        foreach (var document in changedSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var declared = await DeclaredTypesAsync(document, cancellationToken).ConfigureAwait(false);
            if (declared.Count == 0) changedProjects.Add(document.Project.FilePath!);
            else
            {
                changedTypes.AddRange(declared);
                sourceProjects.Add(document.Project.Id);
            }
        }

        var graph = solution.GetProjectDependencyGraph();
        IEnumerable<ProjectId> Dependents(ProjectId id) => graph.GetProjectsThatTransitivelyDependOnThisProject(id).Append(id);
        var whole = projects.Where(project => changedProjects.Contains(project.FilePath!)).SelectMany(project => Dependents(project.Id))
            .Select(id => solution.GetProject(id)?.FilePath).OfType<string>().Where(testProjects.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reached = sourceProjects.SelectMany(Dependents).Distinct().Select(solution.GetProject).OfType<Project>().ToArray();
        var reachedTests = reached.Select(project => project.FilePath!).Where(path => testProjects.Contains(path) && !whole.Contains(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changedFileTests = changedSources.Select(document => document.FilePath!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var uses = reachedTests.Count == 0 ? new Uses(changedTypes.Select(Key)) : await FindUsesAsync(reached.Where(project => !whole.Contains(project.FilePath!)).ToArray(), changedTypes, budget, cancellationToken).ConfigureAwait(false);
        var assemblies = projects.GroupBy(project => project.FilePath!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(project => project.AssemblyName).Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);
        bool Affected(TestMethodEntry test)
        {
            if (whole.Contains(test.ProjectPath) || changedFileTests.Contains(test.Path)) return true;
            if (!reachedTests.Contains(test.ProjectPath)) return false;
            if (uses.IsIncomplete) return true;
            return assemblies.TryGetValue(test.ProjectPath, out var names) && names.Any(assembly =>
                uses.Types.Contains(assembly + "|" + test.ClassName) || uses.Tests.Contains(assembly + "|" + test.ClassName + "|" + test.Method));
        }
        var affected = tests.Where(Affected).Select(test => new AffectedTest(test.ProjectPath, test.ClassName, test.Method)).Distinct().ToArray();
        var status = uses.IsIncomplete ? $"There was too much code to narrow the tests down by what they use, so every test of the {reachedTests.Count:N0} test project{(reachedTests.Count == 1 ? "" : "s")} that depend on the changes is included." : null;
        return new(affected, changedFiles.Count, ignored, !uses.IsIncomplete, status);
    }

    /// <summary>The types the search found to depend on a change, the tests whose own bodies do, and whether it gave up first.</summary>
    private sealed class Uses(IEnumerable<string> changed)
    {
        /// <summary>Changed types, and those that use them outside a test method: each of their tests is affected.</summary>
        public HashSet<string> Types { get; } = new(changed, StringComparer.Ordinal);
        /// <summary>Changed types and every type that uses one anywhere, which is what the search spreads from.</summary>
        public HashSet<string> Reached { get; } = new(changed, StringComparer.Ordinal);
        /// <summary>Test methods that use a changed type in their own declaration, as the type that declares them and the method.</summary>
        public HashSet<string> Tests { get; } = new(StringComparer.Ordinal);
        public bool IsIncomplete { get; set; }
    }

    private static async Task<Uses> FindUsesAsync(IReadOnlyList<Project> projects, IReadOnlyList<INamedTypeSymbol> changedTypes, int budget, CancellationToken cancellationToken)
    {
        var uses = new Uses(changedTypes.Select(Key));
        var documents = projects.SelectMany(project => project.Documents).ToArray();
        // The names the search looks for: the reached types', and their members', so that a call to an extension method counts as well.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in changedTypes) AddNames(type, names);
        int read = 0;
        // Each round looks for uses of the types the one before reached, until no more are.
        for (bool more = true; more;)
        {
            more = false;
            foreach (var document in documents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++read > budget)
                {
                    uses.IsIncomplete = true;
                    return uses;
                }
                if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) continue;
                SemanticModel? model = null;
                foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    if (!names.Contains(name.Identifier.ValueText)) continue;
                    var enclosing = name.FirstAncestorOrSelf<BaseTypeDeclarationSyntax>();
                    // Outside every type, a name only matters in an alias: using Sut = Shop.Cart, global or not, in this file or another.
                    var aliasing = enclosing is null ? name.FirstAncestorOrSelf<UsingDirectiveSyntax>() is { Alias: { } named } ? named.Name.Identifier.ValueText : null : null;
                    if (enclosing is null && aliasing is null) continue;
                    model ??= await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                    if (model is null) break;
                    var info = model.GetSymbolInfo(name, cancellationToken);
                    var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                    if (symbol is IAliasSymbol alias) symbol = alias.Target;
                    // A type made from a reached one, List<Cart> through an alias, reaches it too.
                    var target = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
                    if (target is null || !Reaches(target, uses.Reached)) continue;
                    // Its uses are looked for from the next round on, wherever they are.
                    if (aliasing is not null)
                    {
                        if (names.Add(aliasing)) more = true;
                        continue;
                    }
                    if (model.GetDeclaredSymbol(enclosing!, cancellationToken) is not INamedTypeSymbol user) continue;
                    var key = Key(user);
                    // A test whose own declaration uses it is affected alone; anything else of the type affects all of its tests.
                    var member = name.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault(node => node.Parent == enclosing);
                    if (member is MethodDeclarationSyntax method && model.GetDeclaredSymbol(method, cancellationToken) is IMethodSymbol declared && TestMethods.IsTest(declared))
                        uses.Tests.Add(key + "|" + declared.Name);
                    else uses.Types.Add(key);
                    if (uses.Reached.Add(key))
                    {
                        AddNames(user, names);
                        more = true;
                    }
                }
            }
        }
        return uses;
    }

    private static bool Reaches(ITypeSymbol type, HashSet<string> reached, int depth = 0) => depth < 8 && type switch
    {
        INamedTypeSymbol named => reached.Contains(Key(named)) || named.TypeArguments.Any(argument => Reaches(argument, reached, depth + 1))
            || named.ContainingType is { } outer && Reaches(outer, reached, depth + 1),
        IArrayTypeSymbol array => Reaches(array.ElementType, reached, depth + 1),
        _ => false
    };

    private static void AddNames(INamedTypeSymbol type, HashSet<string> names)
    {
        names.Add(type.Name);
        if (type.Name.EndsWith("Attribute", StringComparison.Ordinal) && type.Name.Length > "Attribute".Length) names.Add(type.Name[..^"Attribute".Length]);
        foreach (var member in type.GetMembers())
            if (!member.IsImplicitlyDeclared && member.CanBeReferencedByName && !member.IsOverride && member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IFieldSymbol or IEventSymbol)
                names.Add(member.Name);
    }

    private static async Task<IReadOnlyList<INamedTypeSymbol>> DeclaredTypesAsync(Document document, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) return [];
        var declarations = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax)
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax).ToArray();
        if (declarations.Length == 0 || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return [];
        return declarations.Select(node => model.GetDeclaredSymbol(node, cancellationToken)).OfType<INamedTypeSymbol>().ToArray();
    }

    /// <summary>A type as the search knows it: by assembly and by the name test adapters write, which is also how a test names its class.</summary>
    private static string Key(INamedTypeSymbol type) => type.ContainingAssembly?.Name + "|" + TestMethods.FullName(type.OriginalDefinition);

    /// <summary>
    /// The projects in whose folder the file is, the innermost ones. A build file (.props or .targets, Directory.Build.props and
    /// Directory.Packages.props among them) counts as well for every project in its folder or below, since MSBuild imports such files upward.
    /// </summary>
    private static string[] Owners(IReadOnlyList<Project> projects, string path)
    {
        var folders = projects.Select(project => project.FilePath!).Distinct(StringComparer.OrdinalIgnoreCase).Select(file => (File: file, Folder: Folder(file))).ToArray();
        var extension = Path.GetExtension(path);
        var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (folders.Where(project => path.StartsWith(project.Folder, StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } containing)
        {
            var innermost = containing.Max(project => project.Folder.Length);
            // What a build writes is not a change to the source.
            var below = path[innermost..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if (below.Length > 1 && below[0] is var top && (top.Equals("bin", StringComparison.OrdinalIgnoreCase) || top.Equals("obj", StringComparison.OrdinalIgnoreCase))
                || extension.Equals(".md", StringComparison.OrdinalIgnoreCase)) return [];
            owners.UnionWith(containing.Where(project => project.Folder.Length == innermost).Select(project => project.File));
        }
        if ((extension.Equals(".props", StringComparison.OrdinalIgnoreCase) || extension.Equals(".targets", StringComparison.OrdinalIgnoreCase))
            && Path.GetDirectoryName(path) is { } directory && Folder(Path.Combine(directory, "x")) is { Length: > 0 } folder)
            owners.UnionWith(folders.Where(project => project.Folder.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Select(project => project.File));
        return [.. owners];
    }

    private static string Folder(string file) => Path.GetDirectoryName(file) is { Length: > 0 } directory ? directory.TrimEnd('/', '\\') + Path.DirectorySeparatorChar : "";

    private static string Full(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "";
        }
    }

    private static void Add<T>(Dictionary<string, List<T>> map, string key, T value)
    {
        if (map.TryGetValue(key, out var list)) list.Add(value); else map[key] = [value];
    }

    private static void Add(Dictionary<string, HashSet<string>> map, string key, string value)
    {
        if (map.TryGetValue(key, out var set)) set.Add(value); else map[key] = new(StringComparer.OrdinalIgnoreCase) { value };
    }
}
