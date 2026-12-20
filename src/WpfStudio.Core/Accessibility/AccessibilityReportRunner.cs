using WpfStudio.Contracts;

namespace WpfStudio.Core.Accessibility;

/// <summary>A project to check: its name, its project file, and how many XAML files it has.</summary>
public sealed record AccessibilityReportTarget(string Name, string ProjectPath, int XamlFiles);

/// <summary>How far a report has got: projects finished out of all of them, and the one being checked now.</summary>
public readonly record struct AccessibilityReportProgress(int Done, int Total, string Project);

/// <summary>A finished report: its Markdown, and the counts a status line needs.</summary>
public sealed record AccessibilityReportResult(string Markdown, int Findings, int Warnings, int FilesChecked, int Projects, bool Cancelled);

/// <summary>
/// Checks one project after another with the language worker's project pass, the same one the Problems list uses, and writes
/// the report. A project whose analysis is refused because its types are still changing is asked again a few times; one that
/// still cannot be checked is listed with the reason. Cancelled part way, the report covers the projects already checked.
/// </summary>
public static class AccessibilityReportRunner
{
    public const int Attempts = 3;

    /// <param name="analyze">The worker's project analysis for one project file.</param>
    /// <returns>Null when it was cancelled before any project was checked.</returns>
    public static async Task<AccessibilityReportResult?> RunAsync(IReadOnlyList<AccessibilityReportTarget> targets,
        Func<string, CancellationToken, Task<XamlProjectAnalysisResult>> analyze, string? root, DateTimeOffset when,
        IProgress<AccessibilityReportProgress>? progress, CancellationToken token, TimeSpan? retryDelay = null)
    {
        var findings = new List<WorkspaceDiagnostic>();
        var projects = new List<AccessibilityReportProject>();
        bool cancelled = false;
        var checking = targets.Where(target => target.XamlFiles > 0).ToArray();
        for (int index = 0; index < checking.Length; index++)
        {
            var target = checking[index];
            progress?.Report(new(index, checking.Length, target.Name));
            try
            {
                projects.Add(await CheckAsync(target, analyze, findings, retryDelay ?? TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
        }
        if (cancelled && projects.Count == 0) return null;
        progress?.Report(new(checking.Length, checking.Length, ""));
        var markdown = AccessibilityReport.Build(findings, projects, root, when, cancelled);
        int warnings = findings.Count(finding => finding.Severity is "Warning" or "Error");
        return new(markdown, findings.Count, warnings, projects.Sum(project => project.FilesChecked), projects.Count, cancelled);
    }

    private static async Task<AccessibilityReportProject> CheckAsync(AccessibilityReportTarget target, Func<string, CancellationToken, Task<XamlProjectAnalysisResult>> analyze,
        List<WorkspaceDiagnostic> findings, TimeSpan retryDelay, CancellationToken token)
    {
        string? refused = null;
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            XamlProjectAnalysisResult result;
            try
            {
                result = await analyze(target.ProjectPath, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return new(target.Name, 0, target.XamlFiles, Status: "Not checked: " + exception.Message.TrimEnd('.') + ".");
            }
            if (!result.Accepted)
            {
                refused = result.Status;
                if (attempt < Attempts) await Task.Delay(retryDelay, token).ConfigureAwait(false);
                continue;
            }
            int analyzed = 0;
            foreach (var file in result.Files)
            {
                if (file.State != "Analyzed") continue;
                analyzed++;
                findings.AddRange(file.Diagnostics.Where(diagnostic => AccessibilityRules.IsAccessibilityDiagnostic(diagnostic.Id))
                    // Counted under the project as the solution names it, whichever target framework the worker analyzed.
                    .Select(diagnostic => diagnostic with { Path = diagnostic.Path ?? file.Path, ProjectName = target.Name }));
            }
            int unavailable = Math.Max(result.Files.Count, result.TotalFiles) - analyzed;
            return new(target.Name, analyzed, unavailable, result.Truncated, result.Truncated ? "More files or findings than one pass covers; not all are listed." : null);
        }
        return new(target.Name, 0, target.XamlFiles, Status: "Not checked: " + (refused ?? "the project could not be analyzed").TrimEnd('.') + ".");
    }
}
