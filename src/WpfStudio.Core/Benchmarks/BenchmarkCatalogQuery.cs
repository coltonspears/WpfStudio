using WpfStudio.Contracts;

namespace WpfStudio.Core.Benchmarks;

/// <summary>What the benchmarks window and the agents' tools ask of a catalog: filters for a class or method, baselines, and what is at a line.</summary>
public static class BenchmarkCatalogQuery
{
    /// <summary>The benchmark classes of one project, in the catalog's order.</summary>
    public static IReadOnlyList<BenchmarkClassEntry> ClassesOf(BenchmarkCatalog catalog, string projectPath) =>
        [.. catalog.Classes.Where(entry => string.Equals(entry.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The --filter patterns that run every benchmark of the class and nothing else.</summary>
    public static IReadOnlyList<string> ClassFilters(BenchmarkCatalog catalog, BenchmarkClassEntry entry) =>
        BenchmarkFilter.ForClass(entry.TypeFilter, [.. entry.Methods.Select(method => method.Name)], ClassesOf(catalog, entry.ProjectPath).Select(other => other.TypeFilter));

    /// <summary>The --filter pattern of one method of the class.</summary>
    public static string MethodFilter(BenchmarkClassEntry entry, BenchmarkMethodEntry method) => BenchmarkFilter.ForMethod(entry.TypeFilter, method.Name);

    /// <summary>The --filter names of the project's baseline methods, which the Ratio column divides by.</summary>
    public static IReadOnlyList<string> Baselines(BenchmarkCatalog catalog, string projectPath) =>
        [.. ClassesOf(catalog, projectPath).SelectMany(entry => entry.Methods.Where(method => method.IsBaseline).Select(method => MethodFilter(entry, method)))];

    /// <summary>
    /// The benchmark method whose declaration holds the line of the file, or else the benchmark class whose declaration holds it
    /// (method null); null when the line is in neither.
    /// </summary>
    public static (BenchmarkClassEntry Class, BenchmarkMethodEntry? Method)? At(BenchmarkCatalog catalog, string path, int line)
    {
        foreach (var entry in catalog.Classes)
            foreach (var method in entry.Methods)
                if (SamePath(method.Path, path) && line >= method.StartLine && line <= method.EndLine) return (entry, method);
        // The innermost class holds the line: a nested class starts after the class it is in.
        var holder = catalog.Classes.Where(entry => SamePath(entry.Path, path) && line >= entry.StartLine && line <= entry.EndLine).MaxBy(entry => entry.StartLine);
        return holder is null ? null : (holder, null);
    }

    /// <summary>The class a result of a run belongs to, by its --filter name; null when the catalog has none that matches.</summary>
    public static (BenchmarkClassEntry Class, BenchmarkMethodEntry Method)? Of(BenchmarkCatalog catalog, string projectPath, BenchmarkResult result)
    {
        foreach (var entry in ClassesOf(catalog, projectPath))
            foreach (var method in entry.Methods)
                if (method.Name == result.Method && BenchmarkFilter.Matches(MethodFilter(entry, method), result.FilterName)) return (entry, method);
        return null;
    }

    /// <summary>The class name as people write it: nested types joined by dots, without the generic arity.</summary>
    public static string DisplayName(BenchmarkClassEntry entry)
    {
        var name = entry.ClassName.Replace('+', '.');
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        while (tick >= 0)
        {
            var end = tick + 1;
            while (end < name.Length && char.IsAsciiDigit(name[end])) end++;
            name = name.Remove(tick, end - tick).Insert(tick, "<>");
            tick = name.IndexOf('`', StringComparison.Ordinal);
        }
        return name;
    }

    private static bool SamePath(string left, string right) => left.Length > 0 && right.Length > 0 &&
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
