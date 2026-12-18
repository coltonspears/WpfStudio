using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Benchmarks;

/// <summary>BenchmarkDotNet's preset jobs, from the quickest check to its own full measurement. Each is one value of its --job switch.</summary>
public enum BenchmarkJob
{
    /// <summary>One launch, one iteration, no warm-up: a smoke check that every benchmark runs, not a measurement.</summary>
    Dry,
    /// <summary>One launch, three warm-up and three measured iterations: quick numbers for a first look or a comparison.</summary>
    Short,
    /// <summary>Two launches, ten warm-up and fifteen measured iterations.</summary>
    Medium,
    /// <summary>As many launches and iterations as BenchmarkDotNet needs for a stable result; the slowest.</summary>
    Default,
}

/// <summary>
/// The <c>dotnet run</c> command that runs a benchmark project in Release with BenchmarkDotNet's own switches after <c>--</c>:
/// which benchmarks (--filter), how long (--job), whether to measure allocations (--memory), a JSON report (--exporters json) and
/// where to write it (--artifacts). The program reads them only when it passes its arguments on, as
/// <c>BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args)</c> does.
/// </summary>
public static class BenchmarkCommandLine
{
    /// <summary>The value of --job for <paramref name="job"/>, as BenchmarkDotNet's command line spells it.</summary>
    public static string JobArgument(BenchmarkJob job) => job switch
    {
        BenchmarkJob.Dry => "dry",
        BenchmarkJob.Short => "short",
        BenchmarkJob.Medium => "medium",
        _ => "default",
    };

    /// <summary>The job a word names: dry, short, medium or default, in any case. Null for anything else.</summary>
    public static BenchmarkJob? ParseJob(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "dry" => BenchmarkJob.Dry,
        "short" or "shortrun" => BenchmarkJob.Short,
        "medium" or "mediumrun" => BenchmarkJob.Medium,
        "default" => BenchmarkJob.Default,
        _ => null,
    };

    /// <summary>Everything after <c>dotnet</c>.</summary>
    public static IReadOnlyList<string> Arguments(string projectPath, IReadOnlyList<string> filters, BenchmarkJob job, bool memory, string artifactsDirectory)
    {
        if (filters.Count == 0) throw new ArgumentException("A run needs at least one filter; * runs every benchmark of the project.", nameof(filters));
        var arguments = new List<string> { "run", "-c", "Release", "--project", projectPath, "--", "--filter" };
        arguments.AddRange(filters);
        arguments.Add("--job");
        arguments.Add(JobArgument(job));
        if (memory) arguments.Add("--memory");
        arguments.AddRange(["--exporters", "json", "--artifacts", artifactsDirectory]);
        return arguments;
    }

    /// <summary>The command as a person would type it, for the Output pane: arguments with spaces or quotes are quoted.</summary>
    public static string Display(IEnumerable<string> arguments)
    {
        var text = new StringBuilder("dotnet");
        foreach (var argument in arguments)
        {
            text.Append(' ');
            if (argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"')) text.Append(argument);
            else text.Append('"').Append(argument.Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
        }
        return text.ToString();
    }

    /// <summary>
    /// The name of a run and of its artifacts folder: the time it started, to the second, which sorts as the runs happened. A second
    /// run in the same second gets a number after it.
    /// </summary>
    public static string RunId(DateTimeOffset startedAt, Func<string, bool> taken)
    {
        var id = startedAt.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        if (!taken(id)) return id;
        for (var n = 2; ; n++)
            if (!taken(id + "-" + n.ToString(CultureInfo.InvariantCulture))) return id + "-" + n.ToString(CultureInfo.InvariantCulture);
    }
}
