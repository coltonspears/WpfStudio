using System.Text;
using System.Text.Json;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Words and reports for cleanup findings, shared by the Cleanup tab and its Copy report and Export commands.</summary>
public static class XamlCleanupReport
{
    /// <summary>What every analysis cannot see, whatever it read; the tab's header says it under the counts.</summary>
    public const string Blind = "Not seen: resources used only from another solution, keys built by joining strings, and lookups by reflection.";

    public static string Title(string kind) => kind switch
    {
        XamlCleanupKinds.WillFail => "Will fail at run time",
        XamlCleanupKinds.UnusedResource => "Unused resources",
        XamlCleanupKinds.UnmergedDictionary => "Dictionaries nothing merges",
        XamlCleanupKinds.DuplicateKey => "Duplicate keys",
        XamlCleanupKinds.UnusedName => "Unused names",
        XamlCleanupKinds.UnusedNamespace => "Unused namespace aliases",
        _ => kind,
    };

    /// <summary>
    /// What an Ignore remembers: the kind, the file relative to the workspace folder and the key, name or alias. It survives
    /// edits that move the finding to another line, and it is the same on every machine the repository is checked out on.
    /// </summary>
    public static string IgnoreKey(XamlCleanupFinding finding, string? workspaceFolder) =>
        finding.Kind + "|" + Relative(finding.Path, workspaceFolder) + "|" + finding.Subject;

    public static string Relative(string path, string? workspaceFolder)
    {
        if (workspaceFolder is null) return path.Replace('\\', '/');
        var relative = Path.GetRelativePath(workspaceFolder, path);
        return (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative).Replace('\\', '/');
    }

    /// <summary>A Markdown report, by kind then file, for pasting into a review or handing to an agent.</summary>
    public static string Markdown(IEnumerable<XamlCleanupFinding> findings, string summary, IReadOnlyList<string>? limits, string? workspaceFolder)
    {
        var text = new StringBuilder();
        text.AppendLine("# XAML cleanup").AppendLine().AppendLine(summary).AppendLine();
        foreach (var limit in limits ?? []) text.Append("- ").AppendLine(limit);
        text.Append("- ").AppendLine(Blind).AppendLine();
        foreach (var kind in findings.GroupBy(finding => finding.Kind))
        {
            text.Append("## ").Append(Title(kind.Key)).Append(" (").Append(kind.Count()).AppendLine(")").AppendLine();
            foreach (var file in kind.GroupBy(finding => finding.Path, StringComparer.OrdinalIgnoreCase))
            {
                text.Append("### ").AppendLine(Relative(file.Key, workspaceFolder)).AppendLine();
                foreach (var finding in file)
                {
                    text.Append("- Line ").Append(finding.Line).Append(", `").Append(finding.Subject.Replace("`", "'", StringComparison.Ordinal)).Append("` (")
                        .Append(finding.Confidence).Append("): ").Append(finding.Reason);
                    if (finding.Fix is { } fix) text.Append(' ').Append(fix);
                    text.AppendLine();
                }
                text.AppendLine();
            }
        }
        return text.ToString().TrimEnd() + Environment.NewLine;
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>The findings as JSON, with paths relative to the workspace folder, for tools and agents.</summary>
    public static string Json(IEnumerable<XamlCleanupFinding> findings, string summary, IReadOnlyList<string>? limits, string? workspaceFolder) =>
        JsonSerializer.Serialize(new
        {
            summary,
            limits = (limits ?? []).Append(Blind).ToArray(),
            findings = findings.Select(finding => new
            {
                kind = finding.Kind,
                title = Title(finding.Kind),
                confidence = finding.Confidence,
                subject = finding.Subject,
                path = Relative(finding.Path, workspaceFolder),
                project = finding.ProjectName,
                line = finding.Line,
                column = finding.Column,
                reason = finding.Reason,
                fix = finding.Fix,
                related = finding.RelatedPath is null ? null : new { path = Relative(finding.RelatedPath, workspaceFolder), line = finding.RelatedLine },
                identical = finding.Identical,
                removable = finding.RemoveStart >= 0,
            }).ToArray(),
        }, Indented);
}
