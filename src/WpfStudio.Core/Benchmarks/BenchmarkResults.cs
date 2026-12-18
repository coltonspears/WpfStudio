using System.Text.Json.Serialization;

namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// What BenchmarkDotNet measured for one benchmark: one method with one set of parameters, in one job. Times are nanoseconds per
/// operation; <see cref="ErrorNs"/> is half the 99.9% confidence interval of the mean, as BenchmarkDotNet's Error column shows it.
/// Garbage collections are per 1,000 operations, as its Gen0, Gen1 and Gen2 columns show them. What a report did not hold is null:
/// a benchmark that failed has no times, and one measured without the memory diagnoser has no allocations.
/// </summary>
/// <param name="Type">The type as BenchmarkDotNet names it: outer types and the type joined by dots, a generic one with its arguments.</param>
/// <param name="Parameters">Its [Params] and arguments as BenchmarkDotNet prints them ("N=10&amp;Text=abc"); empty when it has none.</param>
/// <param name="Job">The job's name as the report gives it (ShortRun, DefaultJob, Dry).</param>
/// <param name="Ratio">Its mean divided by the mean of its class's baseline with the same parameters and job; null without a baseline.</param>
public sealed record BenchmarkResult(string Namespace, string Type, string Method, string Parameters, string Job, string? Runtime,
    double? MeanNs, double? ErrorNs, double? StdDevNs, double? MedianNs, double? AllocatedBytes, double? Gen0, double? Gen1, double? Gen2, double? Ratio = null)
{
    /// <summary>The name --filter matches: namespace, type and method.</summary>
    [JsonIgnore]
    public string FilterName => (Namespace.Length > 0 ? Namespace + "." : "") + Type + "." + Method;

    /// <summary>What one benchmark is called across runs: its name and its parameters. The job is left out, so a Short run compares with a Default one.</summary>
    [JsonIgnore]
    public string Key => Parameters.Length == 0 ? FilterName : FilterName + "(" + Parameters + ")";

    /// <summary>The type and method, without the namespace, as BenchmarkDotNet's tables show them.</summary>
    [JsonIgnore]
    public string ShortName => Type + "." + Method;

    /// <summary>The run measured it: it has a mean.</summary>
    [JsonIgnore]
    public bool HasTime => MeanNs is not null;
}

/// <summary>
/// One run of benchmarks as the history keeps it: when it started, what it ran with which switches, how it ended and what it measured.
/// <see cref="Id"/> also names the run's artifacts folder.
/// </summary>
/// <param name="Filters">The --filter patterns of the run.</param>
/// <param name="ExitCode">How the process ended; null when it was stopped or never started.</param>
/// <param name="Pinned">The user pinned this run as the baseline of its project: later runs are compared with it, and it is kept however old it is.</param>
/// <param name="Note">Why the run measured nothing, or what else the user should know about it.</param>
public sealed record BenchmarkRunRecord(string Id, DateTimeOffset StartedAt, string ProjectPath, IReadOnlyList<string> Filters, BenchmarkJob Job, bool Memory, TimeSpan Duration,
    bool Cancelled, int? ExitCode, IReadOnlyList<BenchmarkResult> Results, bool Pinned = false, string? Note = null, string? Runtime = null, string? BenchmarkDotNetVersion = null)
{
    /// <summary>The run ended by itself, and BenchmarkDotNet's report said what it measured.</summary>
    [JsonIgnore]
    public bool Completed => !Cancelled && ExitCode == 0 && Results.Count > 0;
}
