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
        // A body the compiler moved keeps the name of its class and method until it is given to its method, so that overloads stay apart.
        public readonly Dictionary<(string Name, string Signature, string Path, MethodKind Kind), Dictionary<int, CoverageLine>> Methods = [];
    }

    /// <summary>Written as it is; the body of an async method or an iterator, in a class of its own; a lambda or local function in a method.</summary>
    private enum MethodKind { Source, Body, Nested }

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
        // Classes whose outer type is written without its generic parameters wait until every type of the run is known.
        var later = new List<(CoberturaClass Type, string Path, AssemblyBuilder Assembly, CoverageNames.TypeName Name)>();
        foreach (var report in reports)
        {
            var sources = string.Join('|', report.Sources);
            foreach (var type in report.Classes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!mapped.TryGetValue((sources, type.FileName), out var place)) mapped[(sources, type.FileName)] = place = mapper.Map(report.Sources, type.FileName);
                if (place is not var (path, isLocal)) continue;
                if (!files.ContainsKey(path)) files[path] = (isLocal, []);
                var assemblyName = AssemblyName(type.Package);
                if (!assemblies.TryGetValue(assemblyName, out var assembly)) assemblies[assemblyName] = assembly = new(assemblyName);
                var name = CoverageNames.ParseType(type.Name);
                if (name.OuterArityAtMost is not null) later.Add((type, path, assembly, name));
                else Take(type, path, assembly, name, name.Key);
            }
        }
        foreach (var (type, path, assembly, name) in later) Take(type, path, assembly, name, Outer(assembly, name));

        void Take(CoberturaClass type, string path, AssemblyBuilder assembly, CoverageNames.TypeName name, string typeKey)
        {
            var file = files[path];
            if (!assembly.Types.TryGetValue(typeKey, out var builder)) assembly.Types[typeKey] = builder = new(name.Namespace, name.Name);
            // Box<T> says more than Box<>, which says more than the Box of a lambda's class.
            else if (name.Name.Length > builder.Name.Length) builder.Name = name.Name;
            if (!builder.Parts.TryGetValue(path, out var part)) builder.Parts[path] = part = [];
            Add(part, type.Lines);
            Add(file.Lines, type.Lines);
            foreach (var method in type.Methods)
            {
                var (methodName, isGenerated) = CoverageNames.ParseMethod(method.Name, name.GeneratedFor);
                var kind = !isGenerated ? MethodKind.Source : !method.Name.StartsWith('<') && name.GeneratedFor is { Length: > 0 } ? MethodKind.Body : MethodKind.Nested;
                var key = (methodName, isGenerated ? CoverageNames.MadeClass(type.Name) + "::" + method.Name : method.Signature, path, kind);
                if (!builder.Methods.TryGetValue(key, out var lines)) builder.Methods[key] = lines = [];
                Add(lines, method.Lines);
                Add(part, method.Lines);
                Add(file.Lines, method.Lines);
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The type of that name with the most generic parameters the compiler-made class allows; the one without any when there is none.</summary>
    private static string Outer(AssemblyBuilder assembly, CoverageNames.TypeName name)
    {
        var (key, arity) = (name.Key, 0);
        foreach (var candidate in assembly.Types.Keys)
        {
            if (!candidate.StartsWith(name.Key + "`", StringComparison.Ordinal)) continue;
            if (int.TryParse(candidate.AsSpan(name.Key.Length + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)
                && count > arity && count <= name.OuterArityAtMost) (key, arity) = (candidate, count);
        }
        return key;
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
        // The body of an async method or an iterator is the whole method, which has no lines of its own: each is a method, overloads apart.
        var methods = type.Methods.Where(method => method.Key.Kind != MethodKind.Nested)
            .Select(method => (method.Key.Name, Signature: method.Key.Kind == MethodKind.Body ? "" : method.Key.Signature, method.Key.Path, Lines: method.Value)).ToList();
        // A lambda's or a local function's lines go to the method of that name in the same file. Of overloads, to the one written last before them.
        foreach (var (key, lines) in type.Methods.Where(method => method.Key.Kind == MethodKind.Nested).OrderBy(method => method.Key.Name, StringComparer.Ordinal))
        {
            int first = lines.Count == 0 ? 0 : lines.Keys.Min();
            var owners = methods.Where(method => method.Name == key.Name && string.Equals(method.Path, key.Path, StringComparison.OrdinalIgnoreCase))
                .OrderBy(method => method.Lines.Count == 0 ? 0 : method.Lines.Keys.Min()).ToArray();
            if (owners.Length == 0)
            {
                // Nothing of that name has lines, as for lambdas in a field's initializer.
                methods.Add((key.Name, "", key.Path, new Dictionary<int, CoverageLine>(lines)));
                continue;
            }
            var before = owners.Where(owner => (owner.Lines.Count == 0 ? 0 : owner.Lines.Keys.Min()) <= first).ToArray();
            Add((before.Length > 0 ? before[^1] : owners[0]).Lines, [.. lines.Values]);
        }
        return new(type.Namespace, type.Name,
            type.Parts.OrderBy(part => part.Key, StringComparer.OrdinalIgnoreCase).Select(part => new CoverageTypePart(part.Key, Sorted(part.Value))).ToArray(),
            methods.Select(method => new CoverageMethod(method.Name, method.Signature, method.Path, Sorted(method.Lines)))
                .OrderBy(method => method.Path, StringComparer.OrdinalIgnoreCase).ThenBy(method => method.FirstLine).ToArray());
    }
}
