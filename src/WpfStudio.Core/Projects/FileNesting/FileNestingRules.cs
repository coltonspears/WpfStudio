namespace WpfStudio.Core.Projects.FileNesting;

/// <summary>
/// Which file of a folder each file belongs under, the way Visual Studio nests them in Solution Explorer: code-behind
/// under its XAML, <c>Resources.Designer.cs</c> under <c>Resources.resx</c>, <c>site.min.css</c> under <c>site.css</c>,
/// <c>appsettings.Development.json</c> under <c>appsettings.json</c>. A <c>DependentUpon</c> the project file declares
/// wins over every rule. Names compare without regard to case, a file nests only within its own folder, under at most
/// one parent, never under itself and never in a cycle. The plan for a folder takes a dictionary lookup or a few per
/// file, so it grows with the number of files and no faster.
/// </summary>
public static class FileNestingRules
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    /// <summary>A second extension added to the main file's name: <c>X.xaml.cs</c> under <c>X.xaml</c>.</summary>
    private static readonly HashSet<string> AddedExtensions = new([".xaml.cs", ".xaml.vb", ".razor.cs", ".razor.css", ".cshtml.cs", ".js.map", ".css.map"], StringComparer.OrdinalIgnoreCase);
    /// <summary>Generated C#: <c>X.g.cs</c>, <c>X.g.i.cs</c> and <c>X.generated.cs</c> under <c>X.cs</c>.</summary>
    private static readonly string[] GeneratedSuffixes = [".g.i", ".g", ".generated"];
    /// <summary>Where <c>X.Designer.cs</c> goes, in this order: a resource file, a settings file, a form, a typed dataset.</summary>
    private static readonly string[] DesignerOwners = [".resx", ".settings", "", ".xsd"];

    /// <summary>
    /// The parent of each file of one folder. <paramref name="explicitParents"/> maps a file name to the name its
    /// project item's <c>DependentUpon</c> gives; one that names a file the folder does not have is ignored, and the
    /// rules decide for that file instead.
    /// </summary>
    public static FileNestingPlan Plan(IEnumerable<string> fileNames, FileNestingMode mode, IReadOnlyDictionary<string, string>? explicitParents = null)
    {
        if (mode == FileNestingMode.Off) return FileNestingPlan.Empty;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var name in fileNames)
            if (name.Length > 0 && names.TryAdd(name, name)) order.Add(name);
        string? Find(string candidate) => names.TryGetValue(candidate, out var actual) ? actual : null;
        Dictionary<string, string>? declared = null;
        if (explicitParents is { Count: > 0 })
        {
            declared = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (child, parent) in explicitParents) declared.TryAdd(child, parent);
        }
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? fromProject = null;
        foreach (var name in order)
        {
            if (declared is not null && declared.TryGetValue(name, out var dependentUpon) && Find(dependentUpon.Trim()) is { } owner && !owner.Equals(name, IgnoreCase))
            {
                parents[name] = owner;
                (fromProject ??= new(StringComparer.OrdinalIgnoreCase)).Add(name);
            }
            else if (ParentByRules(name, Find, mode) is { } parent) parents[name] = parent;
        }
        BreakCycles(order, parents, fromProject);
        return new(parents);
    }

    /// <summary>
    /// What changes when a folder already shown nested gains or loses a file: <paramref name="current"/> maps every file
    /// the folder now has to the file it is shown under (null: on its own), and the result names each file whose parent
    /// differs from a fresh <see cref="Plan"/> of the same files, with the parent that plan gives. Applied, the folder is
    /// exactly what planning it from scratch shows, cycle breaking and <c>DependentUpon</c> included, so a file added one
    /// at a time can never end up nested under itself.
    /// </summary>
    public static IReadOnlyList<FileNestingMove> Replan(IReadOnlyDictionary<string, string?> current, FileNestingMode mode, IReadOnlyDictionary<string, string>? explicitParents = null)
    {
        var plan = Plan(current.Keys, mode, explicitParents);
        var moves = new List<FileNestingMove>();
        foreach (var (name, shownUnder) in current)
        {
            var planned = plan.ParentOf(name);
            if (!string.Equals(planned, shownUnder, IgnoreCase)) moves.Add(new(name, planned));
        }
        return moves;
    }

    /// <summary>
    /// The file <paramref name="fileName"/> belongs under by the naming rules alone, or null. <paramref name="find"/>
    /// answers whether the folder holds a name, with the name as the folder spells it, or null when it does not.
    /// </summary>
    public static string? ParentByRules(string fileName, Func<string, string?> find, FileNestingMode mode)
    {
        if (mode == FileNestingMode.Off) return null;
        string? Look(string candidate) => candidate.Length == 0 || candidate.Equals(fileName, IgnoreCase) ? null : find(candidate);
        var extension = Extension(fileName);
        if (extension.Length == 0) return null;
        var stem = fileName[..^extension.Length];
        var inner = Extension(stem);
        if (inner.Length > 0 && AddedExtensions.Contains(inner + extension) && Look(stem) is { } owner) return owner;
        var isCode = extension.Equals(".cs", IgnoreCase) || extension.Equals(".vb", IgnoreCase);
        if (isCode && stem.EndsWith(".Designer", IgnoreCase))
        {
            var form = stem[..^".Designer".Length];
            foreach (var kind in DesignerOwners)
                if (Look(form + (kind.Length == 0 ? extension : kind)) is { } designed) return designed;
        }
        if (extension.Equals(".cs", IgnoreCase))
            foreach (var suffix in GeneratedSuffixes)
                if (stem.EndsWith(suffix, IgnoreCase) && Look(stem[..^suffix.Length] + extension) is { } source) return source;
        if ((extension.Equals(".js", IgnoreCase) || extension.Equals(".css", IgnoreCase)) && stem.EndsWith(".min", IgnoreCase) && Look(stem[..^".min".Length] + extension) is { } full) return full;
        // appsettings.Development.json under appsettings.json; a.b.c.json under a.b.json, else under a.json.
        if (extension.Equals(".json", IgnoreCase) || extension.Equals(".config", IgnoreCase))
            for (var dot = stem.LastIndexOf('.'); dot > 0; dot = stem.LastIndexOf('.', dot - 1))
                if (Look(stem[..dot] + extension) is { } general) return general;
        if (extension.Equals(".css", IgnoreCase) && (Look(stem + ".scss") ?? Look(stem + ".less")) is { } style) return style;
        if (isCode && Look(stem + ".tt") is { } template) return template;
        if (mode == FileNestingMode.WithPartialFiles && isCode)
            for (var dot = stem.LastIndexOf('.'); dot > 0; dot = stem.LastIndexOf('.', dot - 1))
                if (Look(stem[..dot] + extension) is { } main) return main;
        return null;
    }

    /// <summary>The last extension with its dot; none for a name such as <c>.editorconfig</c> that is all extension.</summary>
    private static string Extension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? "" : name[dot..];
    }

    /// <summary>
    /// Takes one link out of every cycle, which only links from the project file can close: a rule's link goes first,
    /// since the project file's word wins. Which one goes depends only on the files in the cycle, the first by name among
    /// those it may be, never on the order the files were listed in, so a folder planned again after a file is added
    /// comes out as it does planned at once. Each file is walked once.
    /// </summary>
    private static void BreakCycles(IReadOnlyList<string> order, Dictionary<string, string> parents, HashSet<string>? fromProject)
    {
        if (fromProject is null) return;
        var state = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // false while on the current walk, true once settled
        var walk = new List<string>();
        foreach (var start in order)
        {
            walk.Clear();
            for (var current = start; ;)
            {
                if (state.TryGetValue(current, out var settled))
                {
                    if (!settled)
                    {
                        var cycle = walk.Skip(walk.IndexOf(current)).ToArray();
                        var byRules = cycle.Where(name => !fromProject.Contains(name)).ToArray();
                        parents.Remove(FirstByName(byRules.Length > 0 ? byRules : cycle));
                    }
                    break;
                }
                state[current] = false;
                walk.Add(current);
                if (!parents.TryGetValue(current, out var next)) break;
                current = next;
            }
            foreach (var name in walk) state[name] = true;
        }
    }

    /// <summary>The first name in the tree's order, ties of case broken the same way every time.</summary>
    private static string FirstByName(IEnumerable<string> names) =>
        names.Order(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).First();
}

/// <summary>A file to show under <see cref="Parent"/>, or on its own in its folder when that is null.</summary>
public readonly record struct FileNestingMove(string Name, string? Parent);

/// <summary>The parent of each nested file of one folder, by name; a file it does not name stands on its own.</summary>
public sealed class FileNestingPlan
{
    private readonly Dictionary<string, string> _parents;
    internal FileNestingPlan(Dictionary<string, string> parents) => _parents = parents;

    public static FileNestingPlan Empty { get; } = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>Each nested file's name and the name of the file it goes under, as the folder spells them.</summary>
    public IReadOnlyDictionary<string, string> Parents => _parents;

    /// <summary>The file <paramref name="fileName"/> goes under, or null when it stands on its own.</summary>
    public string? ParentOf(string fileName) => _parents.TryGetValue(fileName, out var parent) ? parent : null;

    /// <summary>The parent, its parent and so on up to a file that stands on its own.</summary>
    public IEnumerable<string> AncestorsOf(string fileName)
    {
        for (var parent = ParentOf(fileName); parent is not null; parent = ParentOf(parent)) yield return parent;
    }
}
