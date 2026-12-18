using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// A run's results as a GitHub Markdown table, units as BenchmarkDotNet writes them and numbers right-aligned, or as CSV with the raw
/// numbers (nanoseconds, bytes) for a spreadsheet. With a comparison, both add the change from the run it was compared with.
/// </summary>
public static class BenchmarkExport
{
    public static string ToMarkdown(BenchmarkRunRecord run, BenchmarkComparison? comparison = null)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Benchmarks of {Path.GetFileNameWithoutExtension(run.ProjectPath)}, {BenchmarkCommandLine.JobArgument(run.Job)} job, {run.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
        if (run.Runtime is { Length: > 0 } runtime) text.Append(", ").Append(runtime);
        if (comparison?.Against is { } against) text.Append(CultureInfo.InvariantCulture, $"; change from the run of {against.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
        text.AppendLine().AppendLine();
        bool memory = run.Results.Any(result => result.AllocatedBytes is not null), ratio = run.Results.Any(result => result.Ratio is not null);
        var header = new List<(string Name, bool Right)> { ("Method", false), ("Params", false), ("Mean", true), ("Error", true), ("StdDev", true), ("Median", true) };
        if (memory) header.AddRange([("Gen0", true), ("Allocated", true)]);
        if (ratio) header.Add(("Ratio", true));
        if (comparison is not null) header.AddRange([("Change", true), ("Alloc change", true)]);
        text.Append("| ").AppendJoin(" | ", header.Select(column => column.Name)).AppendLine(" |");
        text.Append('|').AppendJoin("|", header.Select(column => column.Right ? " ---: " : " --- ")).AppendLine("|");
        foreach (var result in run.Results)
        {
            var cells = new List<string> { result.ShortName, result.Parameters, BenchmarkFormat.Time(result.MeanNs), BenchmarkFormat.Time(result.ErrorNs), BenchmarkFormat.Time(result.StdDevNs), BenchmarkFormat.Time(result.MedianNs) };
            if (memory) cells.AddRange([BenchmarkFormat.Collections(result.Gen0), BenchmarkFormat.Size(result.AllocatedBytes)]);
            if (ratio) cells.Add(BenchmarkFormat.Ratio(result.Ratio));
            if (comparison is not null)
            {
                var change = comparison.Of(result.Key);
                cells.AddRange([ChangeText(change), change is null ? "" : BenchmarkFormat.SizeChange(change.AllocatedChange)]);
            }
            text.Append("| ").AppendJoin(" | ", cells.Select(Cell)).AppendLine(" |");
        }
        return text.ToString();
    }

    public static string ToCsv(BenchmarkRunRecord run, BenchmarkComparison? comparison = null)
    {
        var text = new StringBuilder("Type,Method,Params,Job,Runtime,Mean (ns),Error (ns),StdDev (ns),Median (ns),Allocated (B),Gen0 per 1000 ops,Gen1 per 1000 ops,Gen2 per 1000 ops,Ratio,Change (%),Allocated change (B)");
        text.AppendLine();
        foreach (var result in run.Results)
        {
            var change = comparison?.Of(result.Key);
            string[] cells =
            [
                (result.Namespace.Length > 0 ? result.Namespace + "." : "") + result.Type, result.Method, result.Parameters, result.Job, result.Runtime ?? "",
                Number(result.MeanNs), Number(result.ErrorNs), Number(result.StdDevNs), Number(result.MedianNs), Number(result.AllocatedBytes),
                Number(result.Gen0), Number(result.Gen1), Number(result.Gen2), Number(result.Ratio), Number(change?.MeanChange * 100), Number(change?.AllocatedChange),
            ];
            text.AppendJoin(",", cells.Select(Csv)).AppendLine();
        }
        return text.ToString();
    }

    /// <summary>A benchmark's change as the results table shows it: an arrow and the percentage, or what else became of it.</summary>
    public static string ChangeText(BenchmarkChange? change) => change?.Kind switch
    {
        BenchmarkChangeKind.Slower => "\u25B2 " + BenchmarkFormat.Percent(change.MeanChange),
        BenchmarkChangeKind.Faster => "\u25BC " + BenchmarkFormat.Percent(change.MeanChange),
        BenchmarkChangeKind.Same => BenchmarkFormat.Percent(change.MeanChange),
        BenchmarkChangeKind.New => "new",
        BenchmarkChangeKind.Removed => "not run",
        _ => "",
    };

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");

    private static string Number(double? value) => value is { } number && double.IsFinite(number) ? number.ToString("R", CultureInfo.InvariantCulture) : "";

    private static string Csv(string text) => text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
