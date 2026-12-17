using System.Globalization;
using System.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Accessibility;

/// <summary>What one project contributed to a report: how many of its XAML files were checked, and how many could not be.</summary>
public sealed record AccessibilityReportProject(string Name, int FilesChecked, int FilesUnavailable, bool Partial = false, string? Status = null);

/// <summary>
/// The accessibility report as Markdown: what was checked, counts per rule and per project, then every finding as
/// <c>File.xaml(line): message</c>, warnings before suggestions. The same text is shown read-only and copied as Markdown.
/// </summary>
public static class AccessibilityReport
{
    public const string Title = "XAML accessibility report";

    /// <param name="findings">Accessibility diagnostics only; others are left out.</param>
    /// <param name="root">The folder paths are written relative to, normally the solution's; null writes them in full.</param>
    public static string Build(IEnumerable<WorkspaceDiagnostic> findings, IReadOnlyList<AccessibilityReportProject> projects, string? root, DateTimeOffset when,
        bool cancelled = false)
    {
        var list = findings.Where(finding => AccessibilityRules.IsAccessibilityDiagnostic(finding.Id))
            .OrderBy(finding => Rank(finding.Severity)).ThenBy(finding => Relative(finding.Path, root), StringComparer.OrdinalIgnoreCase)
            .ThenBy(finding => finding.Line).ThenBy(finding => finding.Column).ThenBy(finding => finding.Id, StringComparer.Ordinal).ToArray();
        int warnings = list.Count(finding => Rank(finding.Severity) == 0), suggestions = list.Length - warnings;
        int files = projects.Sum(project => project.FilesChecked), unavailable = projects.Sum(project => project.FilesUnavailable);
        var text = new StringBuilder();
        text.Append("# ").AppendLine(Title).AppendLine();
        text.Append(cancelled ? "Stopped before the end: " : "").Append("Checked ").Append(Count(files, "XAML file")).Append(" in ").Append(Count(projects.Count, "project"))
            .Append(" on ").Append(when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(". ");
        text.Append(list.Length == 0 ? "Nothing found." : $"{Count(list.Length, "finding")}: {Count(warnings, "warning")}, {Count(suggestions, "suggestion")}.").AppendLine();
        if (unavailable > 0 || projects.Any(project => project.Partial))
            text.AppendLine().Append(unavailable > 0 ? $"{Count(unavailable, "file")} could not be checked" : "Some files could not be checked")
                .AppendLine(": see the projects below. Open or reload their projects, then run the report again.");
        text.AppendLine().AppendLine("Rules that are off in the settings, and suppressed findings (`<!-- a11y: ignore -->`), are not listed.");

        text.AppendLine().AppendLine("## By rule").AppendLine().AppendLine("| Rule | What | Warnings | Suggestions |").AppendLine("|---|---|---:|---:|");
        foreach (var rule in AccessibilityRules.All)
        {
            var mine = list.Where(finding => finding.Id == rule.Id).ToArray();
            if (mine.Length == 0) continue;
            int ruleWarnings = mine.Count(finding => Rank(finding.Severity) == 0);
            text.Append("| ").Append(rule.Id).Append(" | ").Append(Cell(rule.Title)).Append(" | ").Append(ruleWarnings).Append(" | ").Append(mine.Length - ruleWarnings).AppendLine(" |");
        }
        if (list.Length == 0) text.AppendLine("| | Nothing found | 0 | 0 |");

        text.AppendLine().AppendLine("## By project").AppendLine().AppendLine("| Project | Files checked | Warnings | Suggestions | Notes |").AppendLine("|---|---:|---:|---:|---|");
        foreach (var project in projects.OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase))
        {
            var mine = list.Where(finding => string.Equals(finding.ProjectName, project.Name, StringComparison.Ordinal)).ToArray();
            int projectWarnings = mine.Count(finding => Rank(finding.Severity) == 0);
            var note = project.FilesUnavailable > 0 ? $"{Count(project.FilesUnavailable, "file")} not checked" : project.Partial ? "Partly checked" : "";
            if (project.Status is { Length: > 0 } status) note = note.Length == 0 ? status : note + ". " + status;
            text.Append("| ").Append(Cell(project.Name)).Append(" | ").Append(project.FilesChecked).Append(" | ").Append(projectWarnings).Append(" | ")
                .Append(mine.Length - projectWarnings).Append(" | ").Append(Cell(note)).AppendLine(" |");
        }

        foreach (var (heading, rank) in new[] { ("Warnings", 0), ("Suggestions", 1) })
        {
            var group = list.Where(finding => Rank(finding.Severity) == rank).ToArray();
            if (group.Length == 0) continue;
            text.AppendLine().Append("## ").Append(heading).Append(" (").Append(group.Length).AppendLine(")").AppendLine();
            foreach (var finding in group)
                text.Append("- ").Append(Line(finding, root)).AppendLine();
        }
        return text.ToString();
    }

    /// <summary>One finding as a line: <c>Views/Main.xaml(12): message (WSA001)</c>.</summary>
    public static string Line(WorkspaceDiagnostic finding, string? root) =>
        $"{Relative(finding.Path, root)}({finding.Line.ToString(CultureInfo.InvariantCulture)}): {finding.Message} ({finding.Id})";

    private static int Rank(string severity) => severity.Equals("Error", StringComparison.OrdinalIgnoreCase) || severity.Equals("Warning", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

    private static string Relative(string? path, string? root)
    {
        if (path is null) return "(no file)";
        if (root is null) return path;
        var relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative.Replace('\\', '/');
    }

    private static string Count(int count, string noun) => count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");
    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace('\n', ' ').Replace("\r", "", StringComparison.Ordinal);
}
