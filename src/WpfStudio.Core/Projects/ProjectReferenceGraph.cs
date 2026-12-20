namespace WpfStudio.Core.Projects;

/// <summary>
/// Which project references which, by project file path. It answers the one question the reference picker asks before
/// it offers a project: would referencing it make the projects depend on each other in a circle, which MSBuild refuses.
/// </summary>
public sealed class ProjectReferenceGraph
{
    private readonly Dictionary<string, string[]> _references;

    /// <param name="references">Each project's path with the paths of the projects it references.</param>
    public ProjectReferenceGraph(IEnumerable<KeyValuePair<string, IEnumerable<string>>> references) =>
        _references = references.GroupBy(pair => Path.GetFullPath(pair.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.SelectMany(pair => pair.Value).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> ReferencesOf(string project) => _references.GetValueOrDefault(Path.GetFullPath(project)) ?? [];

    /// <summary>
    /// The chain of projects that already leads from <paramref name="candidate"/> back to <paramref name="project"/>,
    /// both ends included, when a reference from the project to the candidate would close a circle; null when it is safe.
    /// A project cannot reference itself, which is the shortest circle.
    /// </summary>
    public IReadOnlyList<string>? CycleThrough(string project, string candidate)
    {
        project = Path.GetFullPath(project);
        candidate = Path.GetFullPath(candidate);
        if (project.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return [project];
        // Breadth first, so the chain shown is the shortest one.
        var cameFrom = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [candidate] = null };
        var pending = new Queue<string>();
        pending.Enqueue(candidate);
        while (pending.TryDequeue(out var current))
        {
            if (current.Equals(project, StringComparison.OrdinalIgnoreCase))
            {
                var chain = new List<string>();
                for (string? step = current; step is not null; step = cameFrom[step]) chain.Add(step);
                chain.Reverse();
                return chain;
            }
            foreach (var next in ReferencesOf(current))
                if (cameFrom.TryAdd(next, current)) pending.Enqueue(next);
        }
        return null;
    }

    /// <summary>The reason to show beside a project that cannot be referenced, naming the projects in between; null when it can.</summary>
    public string? CycleReason(string project, string candidate)
    {
        if (CycleThrough(project, candidate) is not { } chain) return null;
        string Name(string path) => Path.GetFileNameWithoutExtension(path);
        if (chain.Count == 1) return "A project cannot reference itself.";
        return chain.Count == 2 ? $"{Name(candidate)} already references {Name(project)}."
            : $"{Name(candidate)} already depends on {Name(project)}, through {string.Join(", then ", chain.Skip(1).Take(chain.Count - 2).Select(Name))}.";
    }
}
