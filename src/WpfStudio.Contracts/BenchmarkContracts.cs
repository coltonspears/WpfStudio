namespace WpfStudio.Contracts;

/// <summary>
/// A [Params], [ParamsSource] or [ParamsAllValues] field or property of a benchmark class. <paramref name="Values"/> are the values
/// [Params] lists, as they are written in the source; <paramref name="Source"/> names the member [ParamsSource] reads, or says
/// "all values" for [ParamsAllValues].
/// </summary>
public sealed record BenchmarkParameterEntry(string Name, IReadOnlyList<string> Values, string? Source = null);

/// <summary>
/// A method marked [Benchmark]. Lines are 1-based; <paramref name="Line"/> and <paramref name="Column"/> are those of its name, and
/// <paramref name="StartLine"/> to <paramref name="EndLine"/> its whole declaration.
/// </summary>
/// <param name="IsBaseline">[Benchmark(Baseline = true)]: the method the others of its class are measured against.</param>
/// <param name="Arguments">The names of the method's parameters, which [Arguments] or [ArgumentsSource] fill.</param>
/// <param name="ArgumentSets">How many [Arguments] attributes the method has.</param>
/// <param name="ArgumentsSource">The member [ArgumentsSource] names.</param>
public sealed record BenchmarkMethodEntry(string Name, string Path, int Line, int Column, int StartLine, int EndLine, bool IsBaseline = false, string? Description = null,
    IReadOnlyList<string>? Categories = null, IReadOnlyList<string>? Arguments = null, int ArgumentSets = 0, string? ArgumentsSource = null);

/// <summary>A class with [Benchmark] methods, its own or inherited from a class in source.</summary>
/// <param name="ClassName">Its full name as the runtime writes it: nested types after a plus, generic ones with their number of parameters.</param>
/// <param name="TypeFilter">
/// The class as BenchmarkDotNet's --filter matches it: the namespace, the outer types and the type joined by dots, with a wildcard for
/// a generic type's arguments (<c>Shop.Outer.Bench&lt;*&gt;</c>).
/// </param>
/// <param name="MemoryDiagnoser">[MemoryDiagnoser] is on the class, a base class or the assembly, so allocations are measured even without --memory.</param>
/// <param name="Problem">Why BenchmarkDotNet would refuse to run it (sealed, not public, generic without [GenericTypeArguments]); null when nothing is known to be wrong.</param>
public sealed record BenchmarkClassEntry(string ProjectPath, string ClassName, string TypeFilter, string Path, int Line, int Column, int StartLine, int EndLine,
    IReadOnlyList<BenchmarkMethodEntry> Methods, bool MemoryDiagnoser = false, IReadOnlyList<BenchmarkParameterEntry>? Parameters = null, IReadOnlyList<string>? Categories = null,
    string? Problem = null);

/// <summary>A project that references BenchmarkDotNet, directly or through a package or project it references.</summary>
/// <param name="Restored">
/// The project's references hold BenchmarkDotNet, so its benchmarks could be read. False for a project whose file names the package
/// but whose packages are not restored yet: it is listed without benchmarks.
/// </param>
public sealed record BenchmarkProjectEntry(string ProjectPath, string Name, bool Restored = true);

/// <summary>The solution's benchmarks, found by their attributes without building anything.</summary>
/// <param name="Truncated">More benchmark methods were found than a catalog holds; the classes after the limit are left out.</param>
/// <param name="Status">Why the catalog is empty or partial, in a sentence; null when there is nothing to say.</param>
public sealed record BenchmarkCatalog(IReadOnlyList<BenchmarkProjectEntry> Projects, IReadOnlyList<BenchmarkClassEntry> Classes, bool Truncated = false, string? Status = null);
