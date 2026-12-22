using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Build.Insights;

/// <summary>The timing report as plain text, to paste into a pull request or an issue, and as CSV, to open in a spreadsheet.</summary>
public static class BuildInsightWriter
{
    /// <summary>Rows of each list in the text: the slowest ones, which are what a reader looks for.</summary>
    public const int TextRows = 10;

    /// <summary>"Build of Shop.sln (Debug) succeeded in 12.3 s", or says that it did not finish.</summary>
    public static string Headline(BuildInsightReport report, IFormatProvider? culture = null)
    {
        var what = $"{report.Operation} of {report.Scope} ({report.Configuration})";
        var time = BuildInsightFormat.Duration(report.Total, culture);
        return report.Outcome switch
        {
            BuildInsightOutcome.Succeeded => $"{what} succeeded in {time}",
            BuildInsightOutcome.Failed => $"{what} failed after {time}",
            BuildInsightOutcome.Cancelled => $"{what} was cancelled after {time}: the build did not finish",
            _ => $"{what} stopped after {time}: the build did not finish",
        };
    }

    /// <summary>"3 projects: 1 built, 2 up to date, 0 failed · 2 warnings, 0 errors"</summary>
    public static string Counts(BuildInsightReport report)
    {
        var projects = report.Projects.Count == 1 ? "1 project" : $"{report.Projects.Count} projects";
        var other = report.Projects.Count - report.BuiltCount - report.UpToDateCount - report.FailedCount;
        return $"{projects}: {report.BuiltCount} built, {report.UpToDateCount} up to date, {report.FailedCount} failed" + (other > 0 ? $", {other} not compiled" : "")
            + $" · {Plural(report.Warnings, "warning")}, {Plural(report.Errors, "error")}";
    }

    public static string StateText(BuildInsightProjectState state) => state switch
    {
        BuildInsightProjectState.Built => "Built",
        BuildInsightProjectState.UpToDate => "Up to date",
        BuildInsightProjectState.Failed => "Failed",
        _ => "Not compiled",
    };

    public static string ToText(BuildInsightReport report, IReadOnlyList<BuildInsightFinding> findings, BuildInsightComparison? comparison, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string Time(TimeSpan time) => BuildInsightFormat.Duration(time, culture);
        string Share(TimeSpan time) => BuildInsightFormat.Percent(report.ShareOf(time), culture);
        var text = new StringBuilder();
        text.AppendLine(Headline(report, culture));
        text.AppendLine(Counts(report));
        if (report.Restore is { } restore) text.AppendLine("Restore: " + Time(restore));
        text.AppendLine();
        text.AppendLine("What stands out");
        foreach (var finding in findings) text.AppendLine("- " + finding.Text + (finding.Suggestion is { } suggestion ? " " + suggestion : ""));
        text.AppendLine();
        Table(text, "Projects", ["Project", "Time", "Share", "State", "Warnings", "Errors"],
            report.Projects.Take(TextRows * 5).Select(project => new[] { project.Name, report.HasTimings ? Time(project.Time) : "-", report.HasTimings ? Share(project.Time) : "-",
                StateText(project.State), project.Warnings.ToString(culture), project.Errors.ToString(culture) }));
        if (report.HasTimings)
        {
            Table(text, "Slowest targets", ["Target", "Time", "Calls", "Share"],
                report.Targets.Take(TextRows).Select(target => new[] { target.Name, Time(target.Time), target.Calls.ToString(culture), Share(target.Time) }));
            Table(text, "Slowest tasks", ["Task", "Time", "Calls", "Share"],
                report.Tasks.Take(TextRows).Select(task => new[] { task.Name, Time(task.Time), task.Calls.ToString(culture), Share(task.Time) }));
            text.AppendLine("Project times include the time a project waited for the projects it references. Shares are of the build's wall time; work that ran side by side adds up to more than 100%.");
        }
        if (comparison is not null)
        {
            text.AppendLine();
            text.AppendLine($"Compared with the run of {comparison.Previous.StartedAt.ToLocalTime().ToString("g", culture)}: {Time(comparison.TotalBefore)} then, {Time(comparison.TotalNow)} now ({BuildInsightFormat.Change(comparison.Difference, culture)})");
            foreach (var (title, changes) in new[] { ("Projects", comparison.Projects), ("Targets", comparison.Targets) })
                if (changes.Count > 0)
                    Table(text, title + " that changed most", ["Name", "Then", "Now", "Change"],
                        changes.Select(change => new[] { change.Name, BuildInsightFormat.Duration(change.Before, change.BeforeAtMost, culture), BuildInsightFormat.Duration(change.Now, change.NowAtMost, culture), BuildInsightFormat.Change(change, culture) }));
        }
        return text.ToString().TrimEnd() + Environment.NewLine;
    }

    /// <summary>
    /// One table of every project, target and task, with times in whole milliseconds and shares as fractions, written
    /// without the current culture so that any spreadsheet reads the numbers.
    /// </summary>
    public static string ToCsv(BuildInsightReport report)
    {
        var csv = new StringBuilder();
        csv.AppendLine("Kind,Name,Milliseconds,Calls,Share,State,Warnings,Errors");
        string Ms(TimeSpan time) => Math.Round(time.TotalMilliseconds).ToString("0", CultureInfo.InvariantCulture);
        string Fraction(TimeSpan time) => report.ShareOf(time).ToString("0.####", CultureInfo.InvariantCulture);
        foreach (var project in report.Projects)
            csv.AppendLine(string.Join(',', "Project", Field(project.Path), Ms(project.Time), project.Calls.ToString(CultureInfo.InvariantCulture), Fraction(project.Time),
                Field(StateText(project.State)), project.Warnings.ToString(CultureInfo.InvariantCulture), project.Errors.ToString(CultureInfo.InvariantCulture)));
        foreach (var (kind, timings) in new[] { ("Target", report.Targets), ("Task", report.Tasks) })
            foreach (var timing in timings)
                csv.AppendLine(string.Join(',', kind, Field(timing.Name), Ms(timing.Time), timing.Calls.ToString(CultureInfo.InvariantCulture), Fraction(timing.Time), "", "", ""));
        return csv.ToString();
    }

    /// <summary>Quoted when it holds a comma, quote or line break; a leading =, +, - or @ is kept from being read as a formula.</summary>
    private static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static void Table(StringBuilder text, string title, string[] headings, IEnumerable<string[]> rows)
    {
        var all = rows.ToList();
        text.AppendLine(title);
        if (all.Count == 0)
        {
            text.AppendLine("(none)");
            text.AppendLine();
            return;
        }
        var widths = headings.Select((heading, column) => Math.Max(heading.Length, all.Max(row => row[column].Length))).ToArray();
        // The first column reads left to right; numbers line up on the right.
        string Line(string[] cells) => string.Join("  ", cells.Select((cell, column) => column == 0 ? cell.PadRight(widths[column]) : cell.PadLeft(widths[column]))).TrimEnd();
        text.AppendLine(Line(headings));
        text.AppendLine(string.Join("  ", widths.Select(width => new string('-', width))));
        foreach (var row in all) text.AppendLine(Line(row));
        text.AppendLine();
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
