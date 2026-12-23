using WpfStudio.Contracts;

/// <summary>One start in numbers. Times are milliseconds since the load was asked for.</summary>
/// <param name="FirstTabMs">The first C# tab shows diagnostics.</param>
/// <param name="AllTabsMs">Every tab, C# and XAML, has shown diagnostics once.</param>
/// <param name="SettledMs">The last analysis of a tab ended; no tab was analyzed again after it.</param>
/// <param name="LaterTabMs">How long the C# file opened later (<c>--later</c>) took to show diagnostics, from when it was opened.</param>
/// <param name="LongestConnectionWaitMs">The longest that an update, a close or the scan waited for another one's turn with the worker.</param>
internal sealed record Result(string Label, string Start, int Projects, int Tabs, int XamlTabs, int XamlFiles, double LoadedMs, double FirstTabMs, double AllTabsMs,
    double SettledMs, double FirstCountsMs, double AllCountsMs, double XamlCheckedMs, double QuietMs, double LaterTabMs, double LongestConnectionWaitMs, int Analyses, int Unanswered,
    double WorkerCpuSeconds, long WorkerPeakMiB, IReadOnlyDictionary<string, int> ErrorCodes);

internal static class Report
{
    public static void Write(Result result, Timeline timeline, WorkspaceSnapshot snapshot)
    {
        Console.WriteLine($"== {result.Label}: {result.Start}, {result.Projects} projects, {result.Tabs} tabs ({result.XamlTabs} XAML), {result.XamlFiles} XAML files");
        foreach (var issue in snapshot.Issues.Where(issue => issue.Severity == "Info"))
            Console.WriteLine("   " + issue.Message);
        Console.WriteLine($"   {"step",-46} {"n",3} {"max ms",9} {"done at ms",11}");
        foreach (var step in timeline.Steps.GroupBy(step => step.Name).OrderBy(group => group.Max(step => step.EndMs)))
            Console.WriteLine($"   {step.Key,-46} {step.Count(),3} {step.Max(item => item.EndMs - item.StartMs),9:0} {step.Max(item => item.EndMs),11:0}");
        Console.WriteLine($"   loaded {result.LoadedMs:0} | first C# tab {result.FirstTabMs:0} | all tabs {result.AllTabsMs:0} | settled {result.SettledMs:0} after {result.Analyses} analyses"
            + $" | counts {result.FirstCountsMs:0} to {result.AllCountsMs:0} | project XAML {result.XamlCheckedMs:0} | quiet {result.QuietMs:0}"
            + (double.IsNaN(result.LaterTabMs) ? "" : $" | file opened later {result.LaterTabMs:0} after opening"));
        Console.WriteLine($"   longest wait for another request's turn {result.LongestConnectionWaitMs:0} ms; worker {result.WorkerCpuSeconds:0.0} s of processor time, peak {result.WorkerPeakMiB} MiB"
            + (result.Unanswered > 0 ? $"; {result.Unanswered} tabs never had an answer" : ""));
        Console.WriteLine("   errors in the open C# files: " + (result.ErrorCodes.Count == 0 ? "none" : string.Join(", ", result.ErrorCodes.Select(code => $"{code.Key} x{code.Value}"))));
        foreach (var note in timeline.Notes.Take(20))
            Console.WriteLine("   note: " + note);
    }
}
