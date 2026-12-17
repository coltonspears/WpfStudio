namespace WpfStudio.Workspace.Coverage;

/// <summary>
/// Builds one result from the reports of a run: one per test project and framework, each naming the same library again when more than one
/// test project uses it. A line counts as run when any report saw it run.
/// </summary>
public static class CoverageMerger
{
    private sealed class TypeBuilder(string ns, string name)
    {
        public string Namespace = ns, Name = name;
        public readonly Dictionary<string, Dictionary<int, CoverageLine>> Parts = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<(string Name, string Signature, string Path, bool IsGenerated), Dictionary<int, CoverageLine>> Methods = [];
    }

    private sealed class AssemblyBuilder(string name)
    {
        public readonly string Name = name;
        public readonly Dictionary<string, TypeBuilder> Types = new(StringComparer.Ordinal);
    }

    /// <param name="stamp">What a file was like when the run ended; by default it is read from disk, which takes its text once.</param>
    public static CoverageResult Merge(IEnumerable<CoberturaReport> reports, CoveragePathMapper mapper, string collector, DateTimeOffset ranAt,
        Func<string, FileStamp?>? stamp = null, CancellationToken cancellationToken = default)
    {
        var files = new Dictionary<string, (bool IsLocal, Dictionary<int, CoverageLine> Lines)>(StringComparer.OrdinalIgnoreCase);
        var assemblies = new Dictionary<string, AssemblyBuilder>(StringComparer.OrdinalIgnoreCase);
        // The same file name means the same file in every report of the run, so each is mapped once.
        var mapped = new Dictionary<(string Source, string File), (string Path, bool IsLocal)?>();
        foreach (var report in reports)
        {
            var sources = string.Join('|', report.Sources);
            foreach (var type in report.Classes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!mapped.TryGetValue((sources, type.FileName), out var place)) mapped[(sources, type.FileName)] = place = mapper.Map(report.Sources, type.FileName);
                if (place is not var (path, isLocal)) continue;
                if (!files.TryGetValue(path, out var file)) files[path] = file = (isLocal, []);
                var assemblyName = AssemblyName(type.Package);
                if (!assemblies.TryGetValue(assemblyName, out var assembly)) assemblies[assemblyName] = assembly = new(assemblyName);
                var name = CoverageNames.ParseType(type.Name);
                if (!assembly.Types.TryGetValue(name.Key, out var builder)) assembly.Types[name.Key] = builder = new(name.Namespace, name.Name);
                // Box<T> says more than Box<>, which says more than the Box of a lambda's class.
                else if (name.Name.Length > builder.Name.Length) builder.Name = name.Name;
                if (!builder.Parts.TryGetValue(path, out var part)) builder.Parts[path] = part = [];
                Add(part, type.Lines); Add(file.Lines, type.Lines);
                foreach (var method in type.Methods)
                {
                    var (methodName, isGenerated) = CoverageNames.ParseMethod(method.Name, name.GeneratedFor);
                    var key = (methodName, isGenerated ? "" : method.Signature, path, isGenerated);
                    if (!builder.Methods.TryGetValue(key, out var lines)) builder.Methods[key] = lines = [];
                    Add(lines, method.Lines); Add(part, method.Lines); Add(file.Lines, method.Lines);
                }
            }
        }
        stamp ??= ReadStamp;
        var result = assemblies.Values.OrderBy(assembly => assembly.Name, StringComparer.OrdinalIgnoreCase)
            .Select(assembly => new CoverageAssembly(assembly.Name, Nest(assembly.Types.Values).Select(Build).OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray()))
            .ToArray();
        var coverage = files.OrderBy(file => file.Key, StringComparer.OrdinalIgnoreCase)
            .Select(file => new FileCoverage(file.Key, file.Value.IsLocal, Sorted(file.Value.Lines), file.Value.IsLocal ? stamp(file.Key) : null))
            .ToArray();
        return new(ranAt, collector, result, coverage);
    }

    /// <summary>What a file on disk is like now, or null when it cannot be read.</summary>
    public static FileStamp? ReadStamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            return new(info.Length, info.LastWriteTimeUtc.Ticks, CoverageText.Hash(File.ReadAllText(path)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string AssemblyName(string package)
    {
        var name = package.Trim();
        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name.Length == 0 ? "(unknown)" : name;
    }

    private static void Add(Dictionary<int, CoverageLine> lines, IReadOnlyList<CoverageLine> more)
    {
        foreach (var line in more) lines[line.Number] = lines.TryGetValue(line.Number, out var known) ? known.Merge(line) : line;
    }

    private static CoverageLine[] Sorted(Dictionary<int, CoverageLine> lines)
    {
        var sorted = lines.Values.ToArray();
        Array.Sort(sorted, (a, b) => a.Number.CompareTo(b.Number));
        return sorted;
    }

    /// <summary>
    /// A report that nests with a dot names Shop.Calc.Inner as if Shop.Calc were a namespace. When a type of that name is in the same
    /// assembly, the inner one is put under it.
    /// </summary>
    private static IEnumerable<TypeBuilder> Nest(IEnumerable<TypeBuilder> types)
    {
        var all = types.ToArray();
        var byFullName = new Dictionary<string, TypeBuilder>(StringComparer.Ordinal);
        foreach (var type in all) byFullName.TryAdd(FullBareName(type), type);
        // The outermost first, so that a type two levels in finds its parent already in place.
        foreach (var type in all.OrderBy(type => type.Namespace.Length))
        {
            if (!byFullName.TryGetValue(type.Namespace, out var outer) || ReferenceEquals(outer, type)) continue;
            byFullName.Remove(FullBareName(type));
            type.Name = outer.Name + "." + type.Name;
            type.Namespace = outer.Namespace;
            byFullName.TryAdd(FullBareName(type), type);
        }
        return all;
    }

    private static string FullBareName(TypeBuilder type)
    {
        var name = string.Join('.', type.Name.Split('.').Select(part => part.IndexOf('<') is var angle and >= 0 ? part[..angle] : part));
        return type.Namespace.Length == 0 ? name : type.Namespace + "." + name;
    }

    private static CoverageType Build(TypeBuilder type)
    {
        var methods = type.Methods.Where(method => !method.Key.IsGenerated).ToDictionary(method => method.Key, method => method.Value);
        // A lambda's or a state machine's lines go to the method of that name in the same file. Of overloads, to the one written last before them.
        foreach (var (key, lines) in type.Methods.Where(method => method.Key.IsGenerated).OrderBy(method => method.Key.Name, StringComparer.Ordinal))
        {
            int first = lines.Count == 0 ? 0 : lines.Keys.Min();
            var owners = methods.Where(method => method.Key.Name == key.Name && string.Equals(method.Key.Path, key.Path, StringComparison.OrdinalIgnoreCase))
                .Select(method => (method.Key, First: method.Value.Count == 0 ? 0 : method.Value.Keys.Min())).OrderBy(owner => owner.First).ToArray();
            if (owners.Length == 0)
            {
                // Nothing of that name has lines of its own, as for an async method, whose body is all in its state machine.
                var own = (key.Name, "", key.Path, false);
                if (!methods.TryGetValue(own, out var target)) methods[own] = target = [];
                Add(target, [.. lines.Values]);
                continue;
            }
            var before = owners.Where(candidate => candidate.First <= first).ToArray();
            Add(methods[before.Length > 0 ? before[^1].Key : owners[0].Key], [.. lines.Values]);
        }
        return new(type.Namespace, type.Name,
            type.Parts.OrderBy(part => part.Key, StringComparer.OrdinalIgnoreCase).Select(part => new CoverageTypePart(part.Key, Sorted(part.Value))).ToArray(),
            methods.Select(method => new CoverageMethod(method.Key.Name, method.Key.Signature, method.Key.Path, Sorted(method.Value)))
                .OrderBy(method => method.Path, StringComparer.OrdinalIgnoreCase).ThenBy(method => method.FirstLine).ToArray());
    }
}
