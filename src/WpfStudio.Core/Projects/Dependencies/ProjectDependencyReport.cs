using WpfStudio.Contracts;

namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// A reference the project file makes itself, across its target frameworks. <paramref name="Version"/> is what restore chose
/// (several when the frameworks differ); <paramref name="ProjectPath"/> is the referenced project's file for a project reference.
/// </summary>
public sealed record ProjectDependencyEntry(string Kind, string Name, string Version, IReadOnlyList<string> Frameworks, string? ProjectPath,
    DependencyVerdict Verdict = DependencyVerdict.NotChecked, string? Reason = null)
{
    public bool IsProject => Kind == DependencyDirectReference.ProjectKind;
}

/// <summary>
/// One project's references as its last restore records them, and, once checked, whether each is used. <see cref="Note"/> says
/// why the graph is missing or may be out of date; <see cref="CheckStatus"/> why the references could not be checked.
/// </summary>
public sealed record ProjectDependencyReport(string ProjectPath, string ProjectName, DependencyAssets? Assets, IReadOnlyList<ProjectDependencyEntry> References)
{
    public string? Note { get; init; }
    public string? CheckStatus { get; init; }
    public bool IsChecked { get; init; }

    public IReadOnlyList<DependencyTarget> Targets => Assets?.Targets ?? [];

    /// <summary>The first graph that has the package or project, for its children and versions.</summary>
    public DependencyTarget? TargetOf(string name) => Targets.FirstOrDefault(target => target.Find(name) is not null);

    public int CountOf(DependencyVerdict verdict) => References.Count(reference => reference.Verdict == verdict);
}

/// <summary>Builds a project's dependency report: reads its restore file, then classifies its references with what the language worker says its compilations use.</summary>
public static class ProjectDependencyAnalysis
{
    /// <summary>
    /// The project's references from its restore file, unchecked. Reads the file as a stream, so call it off the UI thread.
    /// A project without a restore file lists the references its evaluation found, without what they bring in.
    /// </summary>
    public static ProjectDependencyReport Read(WorkspaceProject project, CancellationToken cancellationToken = default)
    {
        var assetsPath = project.ProjectAssetsPath is { Length: > 0 } listed ? listed
            : Path.Combine(Path.GetDirectoryName(project.ProjectPath) ?? "", "obj", "project.assets.json");
        if (!File.Exists(assetsPath)) return Unrestored(project, File.Exists(Path.Combine(Path.GetDirectoryName(project.ProjectPath) ?? "", "packages.config"))
            ? "This project lists its packages in packages.config, which records no dependency graph. Only its own references are shown."
            : "The project has not been restored, so what its references bring in is unknown. Restore it (Build > Restore) and refresh.");
        DependencyAssets assets;
        try
        {
            assets = DependencyAssetsReader.Read(assetsPath, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Unrestored(project, $"Its restore file could not be read ({exception.Message}). Restore the project and refresh.");
        }
        string? note = null;
        try
        {
            if (File.GetLastWriteTimeUtc(project.ProjectPath) > File.GetLastWriteTimeUtc(assetsPath))
                note = "The project file changed after its last restore, so this may not match it. Restore it (Build > Restore) and refresh.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        if (assets.Targets.Count == 0) note ??= "Its restore file has no dependency graph. Restore the project and refresh.";
        return new ProjectDependencyReport(project.ProjectPath, project.Name, assets, Entries(assets)) { Note = note };
    }

    private static ProjectDependencyReport Unrestored(WorkspaceProject project, string note)
    {
        var references = (project.Dependencies ?? []).Where(dependency => dependency.Kind is "Package" or "Project")
            .Select(dependency => new ProjectDependencyEntry(dependency.Kind, dependency.Kind == "Project" && dependency.Path is { } path ? Path.GetFileNameWithoutExtension(path) : dependency.Name,
                dependency.Version ?? "", [], dependency.Kind == "Project" ? dependency.Path : null,
                DependencyVerdict.CannotTell, "The project has no restore graph to check it against."))
            .DistinctBy(entry => (entry.Kind, entry.Name)).OrderBy(entry => entry.IsProject ? 0 : 1).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new ProjectDependencyReport(project.ProjectPath, project.Name, null, references) { Note = note, IsChecked = true };
    }

    private static ProjectDependencyEntry[] Entries(DependencyAssets assets)
    {
        var entries = new List<ProjectDependencyEntry>();
        foreach (var group in assets.Targets.SelectMany(target => target.Direct.Where(reference => !reference.IsImplicit).Select(reference => (Target: target, Reference: reference)))
            .GroupBy(item => item.Reference.Name, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First().Reference;
            var versions = group.Select(item => item.Reference.Library?.Version ?? item.Reference.Range ?? "").Where(version => version.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
            entries.Add(new(first.Kind, first.Name, string.Join(", ", versions), group.Select(item => item.Target.Framework).ToArray(),
                group.Select(item => item.Reference.Library?.ProjectPath).FirstOrDefault(path => path is not null)));
        }
        return [.. entries.OrderBy(entry => entry.IsProject ? 0 : 1).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The report with each reference classified against the worker's answer. A reference is used when any framework uses it,
    /// unused only when every framework was checked and none needs it, and "cannot tell" otherwise.
    /// </summary>
    public static ProjectDependencyReport Check(ProjectDependencyReport report, ProjectDependencyUseResult use)
    {
        if (report.Assets is null) return report;
        if (use.Compilations.Count == 0)
            return Unchecked(report, use.Status ?? "The language service has no compilation of this project.");
        var perTarget = new List<(DependencyTarget Target, IReadOnlyDictionary<string, DependencyFinding>? Findings)>();
        foreach (var target in report.Targets)
        {
            var compilation = report.Targets.Count == 1 && use.Compilations.Count == 1 ? use.Compilations[0]
                : use.Compilations.FirstOrDefault(item => item.TargetFramework is { } framework && (DependencyNames.SameFramework(target.Framework, framework) || DependencyNames.SameFramework(target.Key, framework)));
            perTarget.Add((target, compilation is null ? null : DependencyUseClassifier.Classify(target, compilation)));
        }
        var references = report.References.Select(entry =>
        {
            var findings = perTarget.Where(item => item.Target.Direct.Any(reference => string.Equals(reference.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
                .Select(item => (item.Target.Framework, Finding: item.Findings?.GetValueOrDefault(entry.Name)
                    ?? new DependencyFinding(DependencyVerdict.CannotTell, $"The language service did not load the {item.Target.Framework} build of the project."))).ToArray();
            if (findings.Length == 0) return entry with { Verdict = DependencyVerdict.CannotTell, Reason = "It is not in the last restore. Restore the project and refresh." };
            string Label((string Framework, DependencyFinding Finding) item) => findings.Length > 1 ? $"{item.Framework}: {item.Finding.Reason}" : item.Finding.Reason;
            int chosen = Array.FindIndex(findings, item => item.Finding.Verdict == DependencyVerdict.Used);
            if (chosen < 0) chosen = Array.FindIndex(findings, item => item.Finding.Verdict != DependencyVerdict.AppearsUnused);
            if (chosen < 0) chosen = 0;
            return entry with { Verdict = findings[chosen].Finding.Verdict, Reason = Label(findings[chosen]) };
        }).ToArray();
        return report with { References = references, IsChecked = true, CheckStatus = null };
    }

    /// <summary>The report with every reference marked "cannot tell" for one reason, such as a project the worker did not load.</summary>
    public static ProjectDependencyReport Unchecked(ProjectDependencyReport report, string reason) => report with
    {
        References = report.References.Select(entry => entry with { Verdict = DependencyVerdict.CannotTell, Reason = reason }).ToArray(),
        IsChecked = true, CheckStatus = reason,
    };

    /// <summary>The line above the tree, for the projects shown: how many references appear unused and how many could not be judged.</summary>
    public static string Summary(IReadOnlyCollection<ProjectDependencyReport> reports)
    {
        if (reports.Count == 0) return "No projects to show.";
        int references = reports.Sum(report => report.References.Count);
        int unused = reports.Sum(report => report.CountOf(DependencyVerdict.AppearsUnused));
        int unknown = reports.Sum(report => report.CountOf(DependencyVerdict.CannotTell));
        int waiting = reports.Count(report => !report.IsChecked);
        var projects = reports.Count == 1 ? "1 project" : $"{reports.Count} projects";
        var text = $"{projects}, {Plural(references, "direct reference")}. {(unused == 1 ? "1 appears unused" : $"{unused} appear unused")}";
        if (unknown > 0) text += $", {unknown} cannot be judged";
        text += ".";
        if (waiting > 0) text += $" {(waiting == 1 ? "1 project is" : $"{waiting} projects are")} not checked yet.";
        return text;
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
