using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.App.Features.Benchmarks;

/// <summary>One entry of a dropdown: what it says, and what it stands for.</summary>
public sealed record BenchmarkChoice<T>(string Text, T Value, string ToolTip = "")
{
    public override string ToString() => Text;
}

public enum BenchmarkNodeKind { Project, Class, Method }

/// <summary>A row of the benchmarks tree: a project, a class or a method, with the --filter patterns its Run button runs.</summary>
public sealed partial class BenchmarkNode(BenchmarkNodeKind kind, string name, string projectPath, IReadOnlyList<string> filters) : ObservableObject
{
    public BenchmarkNodeKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string ProjectPath { get; } = projectPath;
    /// <summary>What Run passes to --filter; empty when the row cannot run (a project that is not restored).</summary>
    public IReadOnlyList<string> Filters { get; } = filters;
    public ObservableCollection<BenchmarkNode> Children { get; } = [];
    /// <summary>Parameters, arguments or the number of benchmarks, beside the name.</summary>
    public string? Detail { get; init; }
    /// <summary>Why BenchmarkDotNet would refuse it, or why it cannot run yet.</summary>
    public string? Problem { get; init; }
    public bool IsBaseline { get; init; }
    public string ToolTip { get; init; } = "";
    public string? Path { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool CanRun => Filters.Count > 0;
    public string Glyph => Kind switch { BenchmarkNodeKind.Project => "Gauge", BenchmarkNodeKind.Class => "SymbolClass", _ => "SymbolMethod" };

    public string RunToolTip => Kind switch
    {
        BenchmarkNodeKind.Project => "Run every benchmark of " + Name,
        BenchmarkNodeKind.Class => "Run the benchmarks of " + Name,
        _ => "Run " + Name,
    };
}

/// <summary>A run in the history dropdown.</summary>
public sealed record BenchmarkRunChoice(BenchmarkRunRecord Run)
{
    public string Text
    {
        get
        {
            var what = Run.Cancelled ? "cancelled" : Run.Results.Count == 0 ? "nothing measured" : Run.Results.Count == 1 ? "1 result" : $"{Run.Results.Count} results";
            return $"{Run.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture)} · {System.IO.Path.GetFileNameWithoutExtension(Run.ProjectPath)} · {BenchmarkCommandLine.JobArgument(Run.Job)} · {what}{(Run.Pinned ? " · baseline" : "")}";
        }
    }

    public override string ToString() => Text;
}

/// <summary>One row of the results table: a benchmark of the selected run, or one the run it is compared with measured and this one did not.</summary>
public sealed class BenchmarkResultLine(BenchmarkResult result, BenchmarkChange? change, bool measured = true)
{
    public BenchmarkResult Result { get; } = result;
    public BenchmarkChange? Change { get; } = change;
    /// <summary>False for a benchmark only the other run measured.</summary>
    public bool Measured { get; } = measured;

    public string Method => Result.ShortName;
    public string Parameters => Result.Parameters.Replace("&", ", ", StringComparison.Ordinal);
    public string Mean => Measured ? BenchmarkFormat.Time(Result.MeanNs) : "";
    public double MeanSort => Measured ? Result.MeanNs ?? double.MaxValue : double.MaxValue;
    public string Error => Measured ? BenchmarkFormat.Time(Result.ErrorNs) : "";
    public double ErrorSort => Measured ? Result.ErrorNs ?? double.MaxValue : double.MaxValue;
    public string Allocated => Measured ? BenchmarkFormat.Size(Result.AllocatedBytes) : "";
    public double AllocatedSort => Measured ? Result.AllocatedBytes ?? -1 : -1;
    public string Ratio => Measured ? BenchmarkFormat.Ratio(Result.Ratio) : "";
    public double RatioSort => Measured ? Result.Ratio ?? double.MaxValue : double.MaxValue;
    public BenchmarkChangeKind ChangeKind => Measured ? Change?.Kind ?? BenchmarkChangeKind.New : BenchmarkChangeKind.Removed;
    /// <summary>The change with its arrow: ▲ slower, ▼ faster.</summary>
    public string ChangeText => Measured ? BenchmarkExport.ChangeText(Change) : "not run";
    public double ChangeSort => Change?.MeanChange ?? double.MinValue;

    public string AllocationText => Change?.Allocation switch
    {
        BenchmarkAllocationChange.More => "\u25B2 " + BenchmarkFormat.SizeChange(Change.AllocatedChange),
        BenchmarkAllocationChange.Less => "\u25BC " + BenchmarkFormat.SizeChange(Change.AllocatedChange),
        _ => "",
    };

    public double AllocationSort => Change?.AllocatedChange ?? 0;
    public bool AllocatesMore => Change?.Allocation == BenchmarkAllocationChange.More;
    public bool IsRegression => Change?.IsRegression ?? false;

    public string ToolTip
    {
        get
        {
            if (!Measured) return "The run it is compared with measured this benchmark, and this run, which chose it, did not.";
            var lines = new List<string> { $"{Result.FilterName}{(Result.Parameters.Length == 0 ? "" : " (" + Parameters + ")")}", $"{Result.Job}{(Result.Runtime is { } runtime ? ", " + runtime : "")}" };
            // A Dry run measures once, so BenchmarkDotNet gives no error for it.
            if (Result.HasTime) lines.Add($"Mean {BenchmarkFormat.Time(Result.MeanNs)}{(Result.ErrorNs is null ? "" : " ± " + BenchmarkFormat.Time(Result.ErrorNs))}, median {BenchmarkFormat.Time(Result.MedianNs)}, standard deviation {BenchmarkFormat.Time(Result.StdDevNs)}");
            else lines.Add("No time: the benchmark failed in this run.");
            if (Result.Gen0 is not null) lines.Add($"Gen0 {BenchmarkFormat.Collections(Result.Gen0)}, Gen1 {BenchmarkFormat.Collections(Result.Gen1)}, Gen2 {BenchmarkFormat.Collections(Result.Gen2)} per 1,000 operations");
            if (Change?.Before is { } before && before.HasTime) lines.Add($"Before: {BenchmarkFormat.Time(before.MeanNs)}{(before.ErrorNs is null ? "" : " ± " + BenchmarkFormat.Time(before.ErrorNs))}, {BenchmarkFormat.Size(before.AllocatedBytes)} allocated");
            lines.Add("Double-click to open the benchmark.");
            return string.Join(Environment.NewLine, lines);
        }
    }
}

/// <summary>A point of the history chart: a run's mean of one benchmark and its error.</summary>
public sealed record BenchmarkChartPoint(double MeanNs, double ErrorNs, string Label, bool IsSelected = false, bool IsBaseline = false);
