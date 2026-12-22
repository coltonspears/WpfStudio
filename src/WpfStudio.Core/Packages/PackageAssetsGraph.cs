using System.Text.Json;

namespace WpfStudio.Core.Packages;

/// <summary>A package of a restore graph and the version restore chose.</summary>
public sealed record AssetsPackage(string Id, string Version)
{
    public override string ToString() => $"{Id} {Version}";
}

/// <summary>One way a package reaches a project: the top-level reference first, the package itself last.</summary>
public sealed record PackageDependencyChain(string Framework, IReadOnlyList<AssetsPackage> Steps)
{
    public string Text => string.Join(" → ", Steps);
}

/// <summary>A package restore brought in without the project asking, and the top-level references it comes through.</summary>
public sealed record TransitivePackage(string Id, string Version, IReadOnlyList<string> BroughtInBy, IReadOnlyList<string> Frameworks);

/// <summary>
/// The dependency graph restore wrote to <c>obj/project.assets.json</c>, per target framework: answers "why is this package here" without
/// running a command or contacting a source. The runtime-specific graphs (net8.0/win-x64) repeat the framework's and are ignored.
/// </summary>
public sealed class PackageAssetsGraph
{
    private readonly Dictionary<string, FrameworkGraph> _frameworks = new(StringComparer.OrdinalIgnoreCase);

    private sealed class FrameworkGraph
    {
        public Dictionary<string, (AssetsPackage Package, List<string> Dependencies)> Nodes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> TopLevel { get; } = [];
    }

    public IReadOnlyList<string> Frameworks => _frameworks.Keys.ToArray();

    /// <summary>Reads the assets file's text. Throws <see cref="JsonException"/> when it is not one.</summary>
    public static PackageAssetsGraph Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = document.RootElement;
        var graph = new PackageAssetsGraph();
        if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object) return graph;
        foreach (var target in targets.EnumerateObject())
        {
            if (target.Name.Contains('/', StringComparison.Ordinal) || target.Value.ValueKind != JsonValueKind.Object) continue;
            var framework = new FrameworkGraph();
            foreach (var library in target.Value.EnumerateObject())
            {
                var slash = library.Name.IndexOf('/', StringComparison.Ordinal);
                if (slash <= 0) continue;
                var id = library.Name[..slash];
                var dependencies = library.Value.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object
                    ? deps.EnumerateObject().Select(d => d.Name).ToList() : [];
                framework.Nodes[id] = (new(id, library.Name[(slash + 1)..]), dependencies);
                // A referenced project is top-level too: what it brings in reaches this project through it.
                if (library.Value.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "project") framework.TopLevel.Add(id);
            }
            graph._frameworks[target.Name] = framework;
        }
        if (root.TryGetProperty("projectFileDependencyGroups", out var groups) && groups.ValueKind == JsonValueKind.Object)
            foreach (var group in groups.EnumerateObject())
            {
                if (!graph._frameworks.TryGetValue(group.Name, out var framework) || group.Value.ValueKind != JsonValueKind.Array) continue;
                // Entries read "Newtonsoft.Json >= 13.0.1"; the ID is everything before the first space.
                foreach (var entry in group.Value.EnumerateArray())
                    if (entry.GetString() is { Length: > 0 } text && text.Split(' ')[0] is { Length: > 0 } id && !framework.TopLevel.Contains(id, StringComparer.OrdinalIgnoreCase)) framework.TopLevel.Insert(0, id);
            }
        return graph;
    }

    /// <summary>True when the project references the package itself in any framework.</summary>
    public bool IsTopLevel(string packageId) => _frameworks.Values.Any(f => f.TopLevel.Contains(packageId, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The shortest chain from each of the project's own references to the package, per framework, shortest first and at most
    /// <paramref name="limit"/> of them. Empty when the package is not in the graph; a top-level package has a chain of one step.
    /// Breadth-first, so a dense graph (the netstandard1.x packages) costs one pass per reference, not one per path.
    /// </summary>
    public IReadOnlyList<PackageDependencyChain> Why(string packageId, int limit = 20)
    {
        var chains = new List<PackageDependencyChain>();
        foreach (var (name, framework) in _frameworks)
        {
            if (!framework.Nodes.ContainsKey(packageId)) continue;
            foreach (var top in framework.TopLevel)
                if (ShortestPath(framework, top, packageId) is { } path)
                    chains.Add(new(name, path.Select(id => framework.Nodes.TryGetValue(id, out var node) ? node.Package : new AssetsPackage(id, "")).ToArray()));
        }
        return chains.OrderBy(chain => chain.Steps.Count).ThenBy(chain => chain.Text, StringComparer.OrdinalIgnoreCase).Take(limit).ToArray();
    }

    /// <summary>The project's own references that bring the package in, in any framework; empty when it is only referenced directly or absent.</summary>
    public IReadOnlyList<string> BroughtInBy(string packageId) => Why(packageId, 200)
        .Where(chain => chain.Steps.Count > 1).Select(chain => chain.Steps[0].Id).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Every package the project gets without referencing it, with the references that bring it in, ordered by ID.</summary>
    public IReadOnlyList<TransitivePackage> TransitivePackages()
    {
        var rows = new Dictionary<string, (string Id, SortedSet<string> Versions, SortedSet<string> Parents, List<string> Frameworks)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, framework) in _frameworks)
        {
            var parents = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var top in framework.TopLevel)
            {
                // Everything reachable from this reference is brought in by it.
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { top };
                var queue = new Queue<string>([top]);
                while (queue.Count > 0)
                    if (framework.Nodes.TryGetValue(queue.Dequeue(), out var node))
                        foreach (var dependency in node.Dependencies.Where(seen.Add))
                        {
                            queue.Enqueue(dependency);
                            if (!parents.TryGetValue(dependency, out var set)) parents[dependency] = set = new(StringComparer.OrdinalIgnoreCase);
                            set.Add(top);
                        }
            }
            foreach (var (id, (package, _)) in framework.Nodes)
            {
                if (framework.TopLevel.Contains(id, StringComparer.OrdinalIgnoreCase)) continue;
                if (!rows.TryGetValue(id, out var row)) rows[id] = row = (package.Id, new(PackageVersions.Comparer), new(StringComparer.OrdinalIgnoreCase), []);
                row.Versions.Add(package.Version);
                row.Frameworks.Add(name);
                if (parents.TryGetValue(id, out var set)) row.Parents.UnionWith(set);
            }
        }
        return rows.Values.OrderBy(row => row.Id, StringComparer.OrdinalIgnoreCase)
            .Select(row => new TransitivePackage(row.Id, string.Join(", ", row.Versions.Reverse()), row.Parents.ToArray(), row.Frameworks)).ToArray();
    }

    private static List<string>? ShortestPath(FrameworkGraph framework, string from, string to)
    {
        var previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [from] = null };
        var queue = new Queue<string>([from]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.Equals(to, StringComparison.OrdinalIgnoreCase))
            {
                var path = new List<string>();
                for (string? step = current; step is not null; step = previous[step]) path.Insert(0, step);
                return path;
            }
            if (framework.Nodes.TryGetValue(current, out var node))
                foreach (var dependency in node.Dependencies)
                    if (previous.TryAdd(dependency, current)) queue.Enqueue(dependency);
        }
        return null;
    }
}
