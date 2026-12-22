namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// What the last restore wrote to a project's <c>obj/project.assets.json</c>: one graph per target framework, the restore's own
/// view of which packages and projects the project uses and what each of them brings with it.
/// </summary>
public sealed class DependencyAssets
{
    /// <summary>The format version: 3 names target graphs after the framework (<c>.NETCoreApp,Version=v8.0</c>), 4 after the target alias (<c>net8.0</c>).</summary>
    public int Version { get; init; }
    /// <summary>The project file the restore was for, as the restore wrote it (backslashes and a drive letter on Windows).</summary>
    public string? ProjectPath { get; init; }
    public string? ProjectName { get; init; }
    public IReadOnlyList<string> PackageFolders { get; init; } = [];
    /// <summary>One graph per target framework; the runtime-specific graphs (<c>net8.0/win-x64</c>) repeat these and are left out.</summary>
    public IReadOnlyList<DependencyTarget> Targets { get; init; } = [];
}

/// <summary>A package or project in a restore graph, with what it puts into the project that uses it.</summary>
public sealed class DependencyLibrary
{
    public required string Name { get; init; }
    public required string Version { get; init; }
    /// <summary><c>package</c> or <c>project</c>, as the restore file says.</summary>
    public required string Type { get; init; }
    public bool IsProject => string.Equals(Type, "project", StringComparison.OrdinalIgnoreCase);
    /// <summary>The names of the packages and projects it depends on.</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = [];
    /// <summary>The assemblies the compiler gets from it, relative to its package folder; <c>_._</c> placeholders are left out.</summary>
    public IReadOnlyList<string> CompileAssets { get; init; } = [];
    public bool HasRuntimeAssets { get; init; }
    /// <summary>MSBuild props or targets files, which can change the build in any way.</summary>
    public IReadOnlyList<string> BuildAssets { get; init; } = [];
    public bool HasContentFiles { get; init; }
    public bool HasNativeAssets { get; init; }
    /// <summary>Shared frameworks (FrameworkReference) or .NET Framework assemblies it adds to the project.</summary>
    public bool HasFrameworkReferences { get; init; }
    /// <summary>Analyzers or source generators, which the compiler runs but does not count as used references.</summary>
    public bool HasAnalyzers { get; init; }
    /// <summary>For a package its folder under a package folder (<c>newtonsoft.json/13.0.3</c>); for a project its project file relative to the restored project.</summary>
    public string? Path { get; init; }
    /// <summary>For a project, its project file as a full path in the restored project's own style; null for a package.</summary>
    public string? ProjectPath { get; init; }

    public override string ToString() => $"{Name} {Version}";
}

/// <summary>A reference the project file makes itself. <paramref name="IsImplicit"/> marks one the SDK adds, which is not the project's own choice.</summary>
public sealed record DependencyDirectReference(string Name, string Kind, string? Range, bool IsImplicit, DependencyLibrary? Library)
{
    public const string PackageKind = "Package", ProjectKind = "Project";
}

/// <summary>Every way a package reaches the project, shortest first. <paramref name="Truncated"/> says more exist than were listed.</summary>
public sealed record DependencyWhy(IReadOnlyList<IReadOnlyList<DependencyLibrary>> Paths, bool Truncated);

/// <summary>The restore graph of one target framework.</summary>
public sealed class DependencyTarget
{
    private readonly Dictionary<string, DependencyLibrary> _libraries;
    private Dictionary<string, List<string>>? _parents;
    private readonly Dictionary<string, HashSet<string>> _closures = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public DependencyTarget(string key, string framework, IEnumerable<DependencyLibrary> libraries, IReadOnlyList<DependencyDirectReference> direct)
    {
        Key = key;
        Framework = framework;
        Direct = direct;
        _libraries = new(StringComparer.OrdinalIgnoreCase);
        foreach (var library in libraries) _libraries.TryAdd(library.Name, library);
    }

    /// <summary>The graph's name in the restore file.</summary>
    public string Key { get; }
    /// <summary>The target framework as the project file names it (<c>net8.0-windows</c>), or the graph's name when that is unknown.</summary>
    public string Framework { get; }
    public IReadOnlyCollection<DependencyLibrary> Libraries => _libraries.Values;
    public IReadOnlyList<DependencyDirectReference> Direct { get; }

    public DependencyLibrary? Find(string name) => _libraries.GetValueOrDefault(name);

    /// <summary>What the package or project depends on directly, in the order the restore file lists it.</summary>
    public IReadOnlyList<DependencyLibrary> ChildrenOf(string name) =>
        Find(name) is { } library ? library.Dependencies.Select(Find).OfType<DependencyLibrary>().ToArray() : [];

    /// <summary>The package or project and everything it brings in, by name.</summary>
    public IReadOnlySet<string> Closure(string name)
    {
        lock (_gate)
        {
            if (_closures.TryGetValue(name, out var known)) return known;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            var pending = new Queue<string>([name]);
            while (pending.TryDequeue(out var current))
                if (Find(current) is { } library)
                    foreach (var dependency in library.Dependencies)
                        if (seen.Add(dependency)) pending.Enqueue(dependency);
            _closures[name] = seen;
            return seen;
        }
    }

    /// <summary>
    /// Every path from one of the project's own references to <paramref name="name"/>, shortest first, the reference first and the
    /// package last. A dense graph can have more paths than anyone reads: at most <paramref name="limit"/> are listed, and the
    /// search stops after a bounded amount of work, saying so.
    /// </summary>
    public DependencyWhy Why(string name, int limit = 50)
    {
        if (Find(name) is not { } target) return new([], false);
        var parents = Parents();
        var distance = DistanceFromReferences();
        if (!distance.TryGetValue(target.Name, out var start)) return new([], false);
        var paths = new List<IReadOnlyList<DependencyLibrary>>();
        // Paths are followed back from the package towards the references, the one that can end soonest first: its length so far plus
        // the shortest way on to a reference. That estimate is exact, so paths come out in order of length, and a dense graph still
        // gives its first paths after a few steps each rather than after every shorter partial path has been tried.
        var pending = new PriorityQueue<Step, (int Estimate, int Length)>();
        pending.Enqueue(new(target, null, 1), (1 + start, -1));
        int work = 0;
        bool truncated = false;
        while (pending.TryDequeue(out var step, out _))
        {
            if (++work > 100_000)
            {
                truncated = true;
                break;
            }
            if (distance[step.Library.Name] == 0)
            {
                if (paths.Count == limit)
                {
                    truncated = true;
                    break;
                }
                var path = new List<DependencyLibrary>(step.Length);
                for (var current = step; current is not null; current = current.Next) path.Add(current.Library);
                paths.Add(path);
            }
            foreach (var parent in parents.GetValueOrDefault(step.Library.Name) ?? [])
                if (distance.TryGetValue(parent, out var remaining) && Find(parent) is { } library && !step.Contains(parent))
                    pending.Enqueue(new(library, step, step.Length + 1), (step.Length + 1 + remaining, -(step.Length + 1)));
        }
        return new(paths, truncated);
    }

    /// <summary>How many steps each package is from the nearest of the project's own references; packages none of them brings in are absent.</summary>
    private Dictionary<string, int> DistanceFromReferences()
    {
        var distance = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        foreach (var root in Direct)
            if (Find(root.Name) is not null && distance.TryAdd(root.Name, 0)) pending.Enqueue(root.Name);
        while (pending.TryDequeue(out var current))
            foreach (var dependency in Find(current)!.Dependencies)
                if (Find(dependency) is not null && distance.TryAdd(dependency, distance[current] + 1)) pending.Enqueue(dependency);
        return distance;
    }

    private Dictionary<string, List<string>> Parents()
    {
        lock (_gate)
        {
            if (_parents is not null) return _parents;
            var parents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var library in _libraries.Values)
                foreach (var dependency in library.Dependencies)
                {
                    if (!parents.TryGetValue(dependency, out var list)) parents[dependency] = list = [];
                    list.Add(library.Name);
                }
            return _parents = parents;
        }
    }

    /// <summary>A path being followed back from the package: <see cref="Next"/> is the step nearer the package.</summary>
    private sealed record Step(DependencyLibrary Library, Step? Next, int Length)
    {
        public bool Contains(string name)
        {
            for (var step = this; step is not null; step = step.Next)
                if (string.Equals(step.Library.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
