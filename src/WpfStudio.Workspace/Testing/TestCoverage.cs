using WpfStudio.Workspace.Coverage;

namespace WpfStudio.Workspace.Testing;

public enum CoverageCollector { Automatic, Coverlet, Microsoft }

/// <summary>Asks a test run to measure which lines its tests reach. <see cref="CoverageCollector.Automatic"/> picks the collector by the project's packages.</summary>
public sealed record CoverageOptions(CoverageCollector Collector = CoverageCollector.Automatic);

/// <summary>What a run with coverage wrote: the collector it used, or why it used none, and a report for each test project and framework.</summary>
public sealed record TestCoverage(CoverageChoice Choice, IReadOnlyList<CoberturaReport> Reports);
