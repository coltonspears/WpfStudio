using System.Globalization;
using System.IO;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.BuildInsights;
using WpfStudio.App.Features.CodeMetrics;
using WpfStudio.App.Features.Dependencies;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;
using WpfStudio.Core.CodeMetrics;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Projects.Dependencies;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the tools for affected tests, code structure, code metrics, build timing and project structure reach it. Each member asks
/// what the feature's own view asks (the Tests pane's Run affected tests, Type hierarchy, Find callers, Code metrics, the timing report,
/// Project dependencies, Project properties), through the same services, and changes nothing those views show. Everything here runs on
/// the UI thread; reading files and restore output goes to the thread pool as the views do.
/// </summary>
public sealed partial class ShellViewModel : IAgentAnalysisShell
{
    // ------------------------------------------------------------------ Tests

    Task<StudioAffectedTests> IAgentAnalysisShell.AffectedTestsForAgentAsync(StudioAffectedBaseline? baseline, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        // An unsaved document is a change the language service already sees; a document never saved has no path to count.
        var unsaved = UnsavedForAgent().Where(path => Path.IsPathFullyQualified(path)).ToArray();
        return Tests.AffectedForAgentAsync(baseline, unsaved, token);
    }

    IReadOnlyDictionary<string, IReadOnlyList<string>> IAgentAnalysisShell.TestTraitsForAgent() => Tests.TraitsForAgent();

    // ------------------------------------------------------------------ Code structure

    async Task<TypeHierarchyResult> IAgentAnalysisShell.TypeHierarchyForAgentAsync(CodePosition position, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        var (text, version, editor) = await AgentBufferAsync(position.Path, synchronize: true, token);
        int offset = OffsetForAgent(text, position);
        // As Type hierarchy does from the editor: XAML travels with its text, since the language worker does not hold it.
        var request = IsXamlPath(position.Path) ? new TypeHierarchyRequest(position.Path, offset, version, text, XamlProjectForAgent(position.Path, editor)) : new TypeHierarchyRequest(position.Path, offset, version);
        return await _workspace.GetTypeHierarchyAsync(request, token);
    }

    async Task<CallHierarchyResult> IAgentAnalysisShell.CallersForAgentAsync(CodePosition position, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        if (IsXamlPath(position.Path)) throw new InvalidOperationException("code_callers reads C# files. Point at the member in its C# source; code_definition gets there from XAML.");
        var (text, version, _) = await AgentBufferAsync(position.Path, synchronize: true, token);
        return await _workspace.FindCallersAsync(new CallHierarchyRequest(position.Path, OffsetForAgent(text, position), version), token);
    }

    // ------------------------------------------------------------------ Code metrics

    /// <summary>
    /// What Calculate in Code metrics measures, project by project, with the thresholds the user set for the workspace; with hotspots, the
    /// change history of the last twelve months read and ranked as the Hotspots tab does. The view itself is left as it is.
    /// </summary>
    async Task<StudioCodeMetrics> IAgentAnalysisShell.CodeMetricsForAgentAsync(string? projectPath, string? filePath, bool hotspots, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        var workspace = Workspace!;
        var metrics = (ICodeMetricHost)this;
        var projects = workspace.Projects.Where(project => project.ProjectPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (filePath is not null && projectPath is null)
            projectPath = projects.FirstOrDefault(project => project.Files.Any(file => !file.IsGenerated && IsPath(file.Path, filePath)))?.ProjectPath
                ?? throw new InvalidOperationException($"{Path.GetFileName(filePath)} does not belong to a loaded C# project, so it cannot be measured.");
        var targets = projectPath is null ? projects : projects.Where(project => IsPath(project.ProjectPath, projectPath)).ToList();
        if (targets.Count == 0) throw new InvalidOperationException(projectPath is null ? "The workspace has no C# project to measure." : $"{Path.GetFileName(projectPath)} is not a C# project, so it has no code metrics.");
        await metrics.SyncEditorsAsync(token);
        var roots = new List<CodeMetricNode>();
        var problems = new List<string>();
        int files = 0, skipped = 0;
        foreach (var project in targets)
        {
            var result = await metrics.GetCodeMetricsAsync(new(0, project.ProjectPath, filePath), token);
            if (result.Accepted)
            {
                roots.Add(CodeMetricTree.Build(result));
                files += result.FilesMeasured;
                skipped += result.GeneratedFilesSkipped;
            }
            else problems.Add($"{project.Name}: {result.Status}");
        }
        var thresholds = (await metrics.LoadThresholdsAsync(workspace.Path, token))?.Clamped() ?? new();
        var rows = roots.SelectMany(root => root.DescendantsAndSelf()).Select(node => new StudioCodeMetric(MetricLevel(node.Level), node.Name, node.Kind,
            node.Ancestor(CodeMetricLevel.Project)?.Name ?? node.Name, node.Level is CodeMetricLevel.Type or CodeMetricLevel.Member ? node.Parent?.Name : null, node.Path, node.Line,
            node.MaintainabilityIndex, node.CyclomaticComplexity, node.DepthOfInheritance, node.ClassCoupling, node.SourceLines, node.ExecutableLines, thresholds.Reason(node))).ToArray();
        if (!hotspots || roots.Count == 0) return new(rows, files, skipped, problems, HotspotsNote: hotspots ? "Nothing was measured, so there are no hotspots." : null);
        var read = await metrics.ReadChangeHistoryAsync(workspace.Path, CodeMetricGitLog.Since(CodeMetricPeriod.TwelveMonths, metrics.Now), token);
        if (read.History is not { } history || read.RepositoryRoot is not { } repository)
            return new(rows, files, skipped, problems, HotspotsNote: read.Message ?? "There is no change history to rank by.");
        IEnumerable<StudioCodeHotspot> Ranked(CodeMetricLevel level) => CodeMetricHotspots.Rank(roots, level, history, repository, limit: 500).Select(hotspot =>
            new StudioCodeHotspot(MetricLevel(level), hotspot.Node.Name, hotspot.Node.Path, hotspot.Node.Line, hotspot.Node.CyclomaticComplexity, hotspot.Changes,
                DateTimeOffset.FromUnixTimeSeconds(hotspot.LastChanged), hotspot.Score));
        var ranked = Ranked(CodeMetricLevel.Member).Concat(Ranked(CodeMetricLevel.Type)).ToArray();
        return new(rows, files, skipped, problems, ranked,
            ranked.Length == 0 ? "None of the measured members or types has both complexity and changes in the last twelve months." : null, history.Commits);
    }

    private static StudioCodeMetricLevel MetricLevel(CodeMetricLevel level) => level switch
    {
        CodeMetricLevel.Project => StudioCodeMetricLevel.Project, CodeMetricLevel.Namespace => StudioCodeMetricLevel.Namespace,
        CodeMetricLevel.Type => StudioCodeMetricLevel.Type, _ => StudioCodeMetricLevel.Member,
    };

    // ------------------------------------------------------------------ Build timing

    /// <summary>The newest timed build of the workspace as the timing report opens it again: from the history it keeps, compared as it compares.</summary>
    async Task<StudioBuildTiming?> IAgentAnalysisShell.BuildTimingForAgentAsync(CancellationToken token)
    {
        if (Workspace is not { } workspace) throw new InvalidOperationException(NoWorkspaceForAgent);
        var runs = await new BuildInsightHistory(((IBuildInsightsHost)this).BuildInsightsDirectory).LoadAsync(workspace.Path, token);
        if (runs.Count == 0) return null;
        var report = runs[0];
        var culture = CultureInfo.InvariantCulture;
        var findings = BuildInsightRules.Evaluate(report, culture).Select(finding => finding.Suggestion is { } suggestion ? finding.Text + " " + suggestion : finding.Text).ToArray();
        string? comparison = null;
        if (BuildInsightHistory.PreviousOf(runs, report) is { } previous)
        {
            var compared = BuildInsightCompare.Compare(previous, report);
            var changes = compared.Projects.Concat(compared.Targets).Where(change => change.Difference != TimeSpan.Zero).OrderByDescending(change => change.Difference.Duration()).Take(5)
                .Select(change => $"{change.Name} {BuildInsightFormat.Duration(change.Before, change.BeforeAtMost, culture)} → {BuildInsightFormat.Duration(change.Now, change.NowAtMost, culture)}");
            comparison = $"Compared with the timed build of {ToolInputTime(previous.StartedAt)}: {BuildInsightFormat.Duration(compared.TotalBefore, culture)} then, {BuildInsightFormat.Duration(compared.TotalNow, culture)} now ({BuildInsightFormat.Change(compared.Difference, culture)})."
                + (changes.Any() ? " Biggest changes: " + string.Join("; ", changes) + "." : "");
        }
        StudioBuildTimingStep Step(BuildInsightTiming timing) => new(timing.Name, timing.Time, timing.Calls, report.ShareOf(timing.Time));
        return new(report.Scope, report.Configuration, report.Operation, report.StartedAt, report.Total, report.Outcome.ToString().ToLowerInvariant(), report.HasTimings, report.Restore,
            [.. report.Projects.Select(project => new StudioBuildTimingProject(project.Name, project.Path, project.Time, report.ShareOf(project.Time), project.State switch
            {
                BuildInsightProjectState.Built => "built", BuildInsightProjectState.UpToDate => "up_to_date", BuildInsightProjectState.Failed => "failed", _ => "not_compiled",
            }, project.Warnings, project.Errors))],
            [.. report.Targets.Select(Step)], [.. report.Tasks.Select(Step)], report.Warnings, report.Errors, findings, comparison, runs.Count - 1);
    }

    private static string ToolInputTime(DateTimeOffset time) => time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ Project dependencies

    IReadOnlyList<StudioProjectNode> IAgentAnalysisShell.ProjectGraphForAgent() => Workspace is not { } workspace ? []
        : [.. workspace.Projects.DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).Select(project => new StudioProjectNode(project.Name, project.ProjectPath,
            [.. (project.Dependencies ?? []).Where(dependency => dependency.Kind == "Project" && dependency.Path is { Length: > 0 }).Select(dependency => dependency.Path!).Distinct(StringComparer.OrdinalIgnoreCase)]))];

    /// <summary>
    /// One project as the Project dependencies view reads and checks it: its restore file off the UI thread, then what its code and XAML
    /// use from the language service. Nothing is restored or removed.
    /// </summary>
    async Task<StudioProjectDependencies> IAgentAnalysisShell.ProjectDependenciesForAgentAsync(string projectPath, bool check, string? why, CancellationToken token)
    {
        if (Workspace is not { } workspace) throw new InvalidOperationException(NoWorkspaceForAgent);
        var project = workspace.Projects.FirstOrDefault(item => IsPath(item.ProjectPath, projectPath)) ?? throw new InvalidOperationException($"{Path.GetFileName(projectPath)} is not a loaded project.");
        var report = await Task.Run(() => ProjectDependencyAnalysis.Read(project, token), token);
        if (check)
        {
            var host = (IProjectDependenciesHost)this;
            if (!_workspace.IsConnected) report = ProjectDependencyAnalysis.Unchecked(report, "The language service is not running, so what the code uses could not be checked.");
            else
            {
                try
                {
                    var use = await host.GetProjectDependencyUseAsync(new(report.ProjectPath, host.OpenXamlOverlays()), token);
                    report = await Task.Run(() => ProjectDependencyAnalysis.Check(report, use), token);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    report = ProjectDependencyAnalysis.Unchecked(report, "The language service could not check it: " + exception.Message);
                }
            }
        }
        var direct = report.References.Select(reference => reference.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var brought = report.Targets.SelectMany(target => target.Libraries).Where(library => !direct.Contains(library.Name) && !string.Equals(library.Name, report.ProjectName, StringComparison.OrdinalIgnoreCase))
            .Select(library => library.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        List<StudioDependencyPath>? paths = null;
        bool truncated = false;
        if (why is not null)
        {
            paths = [];
            foreach (var target in report.Targets.Where(target => target.Find(why) is not null))
            {
                var found = target.Why(why);
                truncated |= found.Truncated;
                paths.AddRange(found.Paths.Select(path => new StudioDependencyPath(target.Framework, [.. path.Select(library => library.ToString())])));
            }
        }
        return new(report.ProjectName, report.ProjectPath, [.. report.Targets.Select(target => target.Framework)],
            [.. report.References.Select(reference => new StudioDependency(reference.Kind, reference.Name, reference.Version, reference.Frameworks, reference.Verdict switch
            {
                DependencyVerdict.Used => "used", DependencyVerdict.AppearsUnused => "appears_unused", DependencyVerdict.CannotTell => "cannot_tell", _ => "not_checked",
            }, reference.Reason, reference.ProjectPath))],
            brought, report.IsChecked, report.Note, report.CheckStatus, paths, truncated);
    }

    // ------------------------------------------------------------------ Project properties

    /// <summary>The settings of the project file as the Project properties form loads them from disk, page by page; the form itself is left as it is.</summary>
    async Task<StudioProjectProperties> IAgentAnalysisShell.ProjectPropertiesForAgentAsync(string projectPath, CancellationToken token)
    {
        var (text, _, exists) = await VerifiedFileWriter.ReadAsync(projectPath, token);
        if (!exists) throw new InvalidOperationException($"{Path.GetFileName(projectPath)} is no longer on disk.");
        var directory = Path.GetDirectoryName(projectPath)!;
        var inherited = await Task.Run(() => InheritedProperties.Find(directory), token);
        ProjectPropertyDocument document;
        try
        {
            document = ProjectPropertyDocument.Parse(text, inherited);
        }
        catch (System.Xml.XmlException exception)
        {
            throw new InvalidOperationException($"{Path.GetFileName(projectPath)} could not be read: {exception.Message} It must be fixed in the editor first.");
        }
        var properties = ProjectPropertyCatalog.For(document.IsSdkStyle).Select(descriptor =>
        {
            var value = descriptor.Name == ProjectPropertyCatalog.FrameworksRow ? ProjectPropertyCatalog.ReadFrameworks(document) : document.Read(descriptor.Name);
            string source = value.Source switch
            {
                PropertySource.Project => "project", PropertySource.Inherited => "inherited", PropertySource.Conditioned => "conditioned", PropertySource.Complex => "complex", _ => "not_set",
            };
            return new StudioProjectProperty(descriptor.Page, descriptor.Name, descriptor.Label, value.Value, source, value.Note);
        }).ToArray();
        IReadOnlyList<string> profiles = [];
        string? launchNote = null;
        if (!document.IsSdkStyle) launchNote = "A .NET Framework project in the legacy format has no launch profiles.";
        else
        {
            var (launch, _, launchExists) = await VerifiedFileWriter.ReadAsync(Path.Combine(directory, "Properties", "launchSettings.json"), token);
            // Only the names: a profile's environment variables can hold secrets, and its command line can too.
            try
            {
                if (launchExists) profiles = [.. LaunchSettingsDocument.Parse(launch).ReadProfiles().Select(profile => profile.Name)];
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException)
            {
                launchNote = @"Properties\launchSettings.json is not valid JSON, so its profiles are not listed.";
            }
        }
        return new(Path.GetFileNameWithoutExtension(projectPath), projectPath, document.IsSdkStyle, properties, profiles, launchNote);
    }
}
