using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.App.Features.AppKeys;

/// <summary>
/// The keyboard map as the agents' tool reads it. The loaded projects and the open documents' text are taken on the UI thread,
/// where the shell lives; reading the files and scanning them run off it. A named project is the only one read.
/// </summary>
public sealed class AppKeysMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : IAppKeysMcpHost
{
    public async Task<AppKeysMcpMap?> ReadAsync(AppKeysMcpQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        bool starting = false;
        IReadOnlyList<AppKeysSource>? sources = null;
        IReadOnlyDictionary<string, string> open = new Dictionary<string, string>();
        // Nothing is thrown on the UI thread: what the shell cannot answer is said once back here.
        await dispatcher.InvokeAsync(() =>
        {
            if (studio.AttachedShell is not IAppKeysHost shell)
            {
                starting = true;
                return;
            }
            if (shell.WorkspacePath is null) return;
            sources = AppKeysSolution.Sources(shell.LoadedProjects);
            open = shell.OpenDocumentTexts();
        }, cancellationToken).ConfigureAwait(false);
        if (starting) throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");
        if (sources is null) return null;
        List<string> names = [.. sources.Select(source => source.Name)];
        if (sources.Count == 0) return new([], null, null, [], [], [], null, [], false);

        var chosen = sources;
        AppKeysProject? project = null;
        if (query.Project is { } wanted)
        {
            project = AppKeysSolution.FindProject(new([.. sources.Select(source => new AppKeysProject(source.Name, source.ProjectPath))], [], [], [], [], false), wanted);
            if (project is null) return new(names, null, null, [], [], [], null, [], false);
            chosen = [.. sources.Where(source => source.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase))];
        }
        var map = await Task.Run(() => AppKeysSolution.ScanAsync(chosen, open, cancellationToken), cancellationToken).ConfigureAwait(false);
        var projectNames = map.Projects.GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First().Name, StringComparer.OrdinalIgnoreCase);
        List<AppKeysMcpRoot> roots = [.. map.Roots.Select(root => new AppKeysMcpRoot(root.Name, root.Kind, root.Path))];

        AppKeysRoot? chosenRoot = null;
        if (query.Root is { } wantedRoot)
        {
            chosenRoot = AppKeysSolution.FindRoot(map, project?.Path, wantedRoot);
            if (chosenRoot is null) return new(names, project?.Name, null, roots, [], [], null, map.Notes, map.Truncated);
        }
        var keys = map.RowsOf(project?.Path, chosenRoot?.Key).Select(row => new AppKeysMcpKey(row.GestureText, Kind(row.Kind), row.Command, row.Path, row.Line, row.Column,
            row.Root, row.Scope, projectNames.GetValueOrDefault(row.Project, ""))).ToList();
        var findings = map.FindingsOf(project?.Path, chosenRoot?.Key).Select(finding => new AppKeysMcpFinding(finding.Id, Severity(finding.Severity), finding.Message, finding.Hint,
            finding.Path, finding.Line, finding.Column, finding.GestureText.Length == 0 ? null : finding.GestureText)).ToList();
        List<AppKeysMcpKeyState>? grid = query.FreeWith is { } with
            ? [.. AppKeysFreeKeys.Grid(map, project?.Path, chosenRoot?.Key, Modifiers(with)).Select(key => new AppKeysMcpKeyState(key.Gesture.Display, Use(key.Use), key.Tip))]
            : null;
        return new(names, project?.Name, chosenRoot?.Name, roots, keys, findings, grid, map.Notes, map.Truncated);
    }

    private static AppKeysModifiers Modifiers(AppKeysMcpModifiers modifiers) =>
        (modifiers.HasFlag(AppKeysMcpModifiers.Alt) ? AppKeysModifiers.Alt : AppKeysModifiers.None)
        | (modifiers.HasFlag(AppKeysMcpModifiers.Control) ? AppKeysModifiers.Control : AppKeysModifiers.None)
        | (modifiers.HasFlag(AppKeysMcpModifiers.Shift) ? AppKeysModifiers.Shift : AppKeysModifiers.None)
        | (modifiers.HasFlag(AppKeysMcpModifiers.Windows) ? AppKeysModifiers.Windows : AppKeysModifiers.None);

    private static AppKeysMcpKind Kind(AppKeysKind kind) => kind switch
    {
        AppKeysKind.KeyBinding => AppKeysMcpKind.KeyBinding,
        AppKeysKind.MouseBinding => AppKeysMcpKind.MouseBinding,
        AppKeysKind.CommandGesture => AppKeysMcpKind.CommandGesture,
        AppKeysKind.BuiltIn => AppKeysMcpKind.BuiltIn,
        AppKeysKind.MenuText => AppKeysMcpKind.MenuText,
        _ => AppKeysMcpKind.AccessKey,
    };

    private static AppKeysMcpKeyUse Use(AppKeysKeyUse use) => use switch
    {
        AppKeysKeyUse.Free => AppKeysMcpKeyUse.Free,
        AppKeysKeyUse.Taken => AppKeysMcpKeyUse.Taken,
        AppKeysKeyUse.AccessKey => AppKeysMcpKeyUse.AccessKey,
        AppKeysKeyUse.MenuTextOnly => AppKeysMcpKeyUse.MenuTextOnly,
        AppKeysKeyUse.HandledByControl => AppKeysMcpKeyUse.HandledByControl,
        AppKeysKeyUse.Reserved => AppKeysMcpKeyUse.Reserved,
        _ => AppKeysMcpKeyUse.NotAllowed,
    };

    private static ProblemSeverity Severity(string severity) => severity switch
    {
        "Error" => ProblemSeverity.Error,
        "Warning" => ProblemSeverity.Warning,
        _ => ProblemSeverity.Info,
    };
}
