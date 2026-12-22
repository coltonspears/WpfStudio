using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>Modifier keys, numbered as WPF's ModifierKeys numbers them.</summary>
[Flags]
public enum AppKeysMcpModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

/// <param name="Project">A WPF project by its name or project file, as the agent wrote it; null for every one.</param>
/// <param name="Root">A window or view by its name, file, path or class, as the agent wrote it; null for every one.</param>
/// <param name="FreeWith">The modifiers to find free keys with; null to find none.</param>
public sealed record AppKeysMcpQuery(string? Project, string? Root, AppKeysMcpModifiers? FreeWith);

/// <summary>A window, view or class with keys of its own.</summary>
/// <param name="Kind">Its root element (Window, UserControl, Page…), "code" for a class that makes its keys in C#, or "class binding".</param>
public sealed record AppKeysMcpRoot(string Name, string Kind, string Path);

/// <summary>Where a key of the map comes from.</summary>
public enum AppKeysMcpKind { KeyBinding, MouseBinding, CommandGesture, BuiltIn, MenuText, AccessKey }

/// <summary>One key of the map.</summary>
/// <param name="Gesture">Ctrl+S, LeftDoubleClick, Alt+F for an access key, "set in code" when code or a binding chooses it.</param>
/// <param name="Does">The command it runs (a binding path, ApplicationCommands.Save), or what an access key focuses or presses.</param>
/// <param name="Root">The window or view it belongs to.</param>
/// <param name="Scope">Where it works: the window, the element that owns the binding, the menu level of an access key.</param>
public sealed record AppKeysMcpKey(string Gesture, AppKeysMcpKind Kind, string Does, string Path, int Line, int Column, string Root, string Scope, string Project);

/// <summary>A problem with the app's keys.</summary>
/// <param name="Rule">XAMLKEY001 to XAMLKEY009, or WSA005 for two equal access keys.</param>
/// <param name="Fix">What to change.</param>
/// <param name="Gesture">The gesture it is about, when it is about one.</param>
public sealed record AppKeysMcpFinding(string Rule, ProblemSeverity Severity, string Message, string Fix, string Path, int Line, int Column, string? Gesture = null);

/// <summary>What a key of the free-key grid is with the chosen modifiers.</summary>
public enum AppKeysMcpKeyUse { Free, Taken, AccessKey, MenuTextOnly, HandledByControl, Reserved, NotAllowed }

/// <summary>A key of the grid that is not free, and why.</summary>
public sealed record AppKeysMcpKeyState(string Gesture, AppKeysMcpKeyUse Use, string Why);

/// <summary>The keyboard map as the IDE read it for a query.</summary>
/// <param name="Projects">Every WPF project of the open solution, by name.</param>
/// <param name="Project">The project the query named, by name; null when it named none or one that is not there.</param>
/// <param name="Root">The window or view the query named, by name; null when it named none or one without keys.</param>
/// <param name="Roots">The windows and views with keys in the project, or in every project.</param>
/// <param name="Keys">The keys of the project and root, sorted by gesture.</param>
/// <param name="Findings">Their problems, errors first.</param>
/// <param name="Grid">With <see cref="AppKeysMcpQuery.FreeWith"/>: A–Z, 0–9 and F1–F12 with those modifiers, in that order.</param>
/// <param name="Truncated">The scan stopped at its budget of files or rows; <paramref name="Notes"/> say where.</param>
public sealed record AppKeysMcpMap(IReadOnlyList<string> Projects, string? Project, string? Root, IReadOnlyList<AppKeysMcpRoot> Roots, IReadOnlyList<AppKeysMcpKey> Keys,
    IReadOnlyList<AppKeysMcpFinding> Findings, IReadOnlyList<AppKeysMcpKeyState>? Grid, IReadOnlyList<string> Notes, bool Truncated);

/// <summary>The keyboard map of the app the open solution builds, read from its source. May be called from any thread.</summary>
public interface IAppKeysMcpHost
{
    /// <summary>
    /// Reads the WPF projects' XAML and C# (open documents as the editor has them) and answers the query. Null when no solution is open.
    /// Throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot read.
    /// </summary>
    Task<AppKeysMcpMap?> ReadAsync(AppKeysMcpQuery query, CancellationToken cancellationToken);
}

/// <param name="Scope">What was read: a window or view and its project, a project, or every WPF project.</param>
/// <param name="TotalKeys">Keys in the scope, listed or not.</param>
/// <param name="TotalFindings">Problems in the scope, listed or not.</param>
/// <param name="Findings">Problems with the keys, errors first, each with a fix.</param>
/// <param name="Truncated">Something was left out: a list was cut at its bound, or the scan stopped at its budget. The notes say what.</param>
/// <param name="Keys">The keys, sorted by gesture. Left out with findingsOnly or freeWith.</param>
/// <param name="FreeKeys">With freeWith: the gestures of A–Z, 0–9 and F1–F12 that nothing in the scope uses.</param>
/// <param name="UsedKeys">With freeWith: the other keys of the grid, with what uses or forbids each.</param>
/// <param name="Roots">The windows and views with keys, for the root argument. Listed when no root was given.</param>
/// <param name="Projects">The WPF projects, for the project argument. Listed when no project was given.</param>
public sealed record AppKeysMapResult(string Scope, int TotalKeys, int TotalFindings, int Errors, int Warnings, IReadOnlyList<AppKeysMcpFinding> Findings, bool Truncated,
    IReadOnlyList<AppKeysMcpKey>? Keys = null, IReadOnlyList<string>? FreeKeys = null, IReadOnlyList<AppKeysMcpKeyState>? UsedKeys = null,
    IReadOnlyList<AppKeysMcpRoot>? Roots = null, IReadOnlyList<string>? Projects = null, IReadOnlyList<string>? Notes = null);

/// <summary>The keyboard map of the WPF app being built: its shortcuts, mouse gestures and access keys, their problems, and the shortcuts still free.</summary>
public sealed class AppKeysToolProvider(IAppKeysMcpHost host) : IMcpToolProvider
{
    public string Id => "app-keys";
    public string Title => "Keyboard map of the app";
    public string Summary => "Read the shortcuts, mouse gestures and access keys of the WPF app being built, the problems with them, and which shortcuts are still free.";

    public string Instructions =>
        """
        wpf_key_map reads the keys of the app the solution builds from its XAML and C#, without a build and without running it. Before adding a shortcut, call it with freeWith (Ctrl, Ctrl+Shift, Alt…) and the root the key will belong to, and pick one of freeKeys. After changing bindings, menus or access keys, call it with findingsOnly to check them.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new AppKeysTools(host));
}

internal sealed class AppKeysTools(IAppKeysMcpHost host)
{
    internal const int MostKeys = 300, MostFindings = 100, MostRoots = 100, MostProjects = 50, MostGrid = 48, MostNotes = 5, MostName = 260, MostModifiers = 40;

    private static readonly Dictionary<string, AppKeysMcpModifiers> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = AppKeysMcpModifiers.Control, ["Control"] = AppKeysMcpModifiers.Control, ["Alt"] = AppKeysMcpModifiers.Alt, ["Shift"] = AppKeysMcpModifiers.Shift,
        ["Win"] = AppKeysMcpModifiers.Windows, ["Windows"] = AppKeysMcpModifiers.Windows,
    };

    [McpServerTool(Name = "wpf_key_map", Title = "Keyboard map of the app", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The keyboard map of the WPF app the open solution builds, read from its XAML and C# without a build (open files as the editor has them): every KeyBinding and MouseBinding, in XAML or code; the gestures of the commands the app defines; WPF's own command gestures (Ctrl+C, Ctrl+S…) where a CommandBinding takes them up; menu InputGestureText; and access keys (Alt and the underlined letter). Each with what it does, the file and line it is written on, and where it works. It also lists their problems, each with a fix: gestures WPF refuses or cannot read, a gesture bound twice, a menu that shows a gesture nothing binds or another command's, keys a TextBox or ListBox takes before the binding, letters without Ctrl or Alt that fire while typing, top-level menus without an access key, and equal access keys. With freeWith it answers which shortcuts are free instead of listing the keys. Bounded: truncated says when a list was cut; narrow with project and root.")]
    public async Task<AppKeysMapResult> KeyMap(
        [Description("A WPF project of the open solution, by name or project file. Omit for every WPF project; the result lists them.")] string? project = null,
        [Description("A window or view with keys, by name (MainWindow), file (MainWindow.xaml), path or class. Omit for every one; the result lists them.")] string? root = null,
        [Description("Only the problems, without the list of keys.")] bool findingsOnly = false,
        [Description("Modifiers to find free shortcuts with: Ctrl, Alt, Shift and Win joined with +, such as Ctrl+Shift; or none for keys alone. Returns which of A–Z, 0–9 and F1–F12 are free with them in the root (with the views it shows and the windows that show it) or the project, and what uses the others.")] string? freeWith = null,
        CancellationToken cancellationToken = default)
    {
        var query = new AppKeysMcpQuery(Name(project, nameof(project)), Name(root, nameof(root)), Modifiers(freeWith));
        var map = await host.ReadAsync(query, cancellationToken).ConfigureAwait(false)
            ?? throw new McpException("No solution is open in the IDE, so there is no app to map. Ask the user to open one, then call again.");
        if (map.Projects.Count == 0)
            return new("no WPF project", 0, 0, 0, 0, [], false, Notes: ["No project of the open solution has XAML files, so there are no WPF keys to map."]);
        if (query.Project is not null && map.Project is null)
            throw new McpException($"No WPF project is named '{query.Project}'. The WPF projects are: {List(map.Projects, MostProjects)}.");
        if (query.Root is not null && map.Root is null)
            throw new McpException($"No window or view named '{query.Root}' has keys{(map.Project is null ? "" : " in " + map.Project)}. "
                + (map.Roots.Count == 0 ? "None has any." : $"Those that do: {List(map.Roots.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), MostRoots)}."));

        var notes = map.Notes.Take(MostNotes).Select(note => ToolInput.Clip(note, 400)!).ToList();
        bool listKeys = !findingsOnly && query.FreeWith is null;
        bool truncated = map.Truncated || map.Notes.Count > MostNotes;
        if (listKeys && map.Keys.Count > MostKeys)
        {
            truncated = true;
            notes.Add($"Only the first {MostKeys} of {map.Keys.Count} keys are listed. Pass project or root to see the rest.");
        }
        if (map.Findings.Count > MostFindings)
        {
            truncated = true;
            notes.Add($"Only the first {MostFindings} of {map.Findings.Count} problems are listed, errors first. Pass project or root to see the rest.");
        }
        bool listRoots = query.Root is null && !findingsOnly;
        if (listRoots && map.Roots.Count > MostRoots)
        {
            truncated = true;
            notes.Add($"Only {MostRoots} of the {map.Roots.Count} windows and views with keys are listed.");
        }
        bool listProjects = query.Project is null && map.Projects.Count > 1;
        if (listProjects && map.Projects.Count > MostProjects)
        {
            truncated = true;
            notes.Add($"Only {MostProjects} of the {map.Projects.Count} WPF projects are listed.");
        }
        if (map.Keys.Count == 0) notes.Add("No key binding, mouse binding, command gesture, menu gesture or access key was found here.");

        string[]? free = null;
        AppKeysMcpKeyState[]? used = null;
        if (query.FreeWith is not null)
        {
            var grid = (map.Grid ?? []).Take(MostGrid).ToList();
            free = [.. grid.Where(key => key.Use == AppKeysMcpKeyUse.Free).Select(key => key.Gesture)];
            used = [.. grid.Where(key => key.Use != AppKeysMcpKeyUse.Free).Select(key => key with { Why = ToolInput.Clip(key.Why, 400)! })];
            if (free.Length == 0) notes.Add("No key of A–Z, 0–9 and F1–F12 is free with these modifiers here; try others.");
        }

        return new(Scope(map), map.Keys.Count, map.Findings.Count,
            map.Findings.Count(finding => finding.Severity == ProblemSeverity.Error), map.Findings.Count(finding => finding.Severity == ProblemSeverity.Warning),
            [.. map.Findings.Take(MostFindings).Select(Clipped)], truncated,
            listKeys ? [.. map.Keys.Take(MostKeys).Select(Clipped)] : null, free, used,
            listRoots && map.Roots.Count > 0 ? [.. map.Roots.Take(MostRoots)] : null,
            listProjects ? [.. map.Projects.Take(MostProjects)] : null,
            notes.Count > 0 ? notes : null);
    }

    private static string Scope(AppKeysMcpMap map) =>
        map.Root is not null ? map.Project is null ? map.Root : $"{map.Root} in {map.Project}"
        : map.Project ?? (map.Projects.Count == 1 ? map.Projects[0] : "every WPF project");

    private static AppKeysMcpKey Clipped(AppKeysMcpKey key) =>
        key with { Gesture = ToolInput.Clip(key.Gesture, 100)!, Does = ToolInput.Clip(key.Does, 300)!, Scope = ToolInput.Clip(key.Scope, 300)! };

    private static AppKeysMcpFinding Clipped(AppKeysMcpFinding finding) =>
        finding with { Message = ToolInput.Clip(finding.Message, 600)!, Fix = ToolInput.Clip(finding.Fix, 400)!, Gesture = ToolInput.Clip(finding.Gesture, 100) };

    private static string List(IReadOnlyList<string> names, int most) =>
        string.Join(", ", names.Take(most)) + (names.Count > most ? $" and {names.Count - most} more" : "");

    /// <summary>A project or root as written, trimmed; null when it is empty.</summary>
    internal static string? Name(string? text, string argument)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        if (trimmed.Length > MostName) throw new McpException($"{argument} is at most {MostName} characters: a name, a file name or a path.");
        if (trimmed.Any(char.IsControl)) throw new McpException($"{argument} is a name, a file name or a path, without control characters.");
        return trimmed;
    }

    /// <summary>The modifiers freeWith names; null when it is empty.</summary>
    internal static AppKeysMcpModifiers? Modifiers(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        if (trimmed.Length > MostModifiers) throw new McpException($"freeWith is at most {MostModifiers} characters, such as Ctrl+Shift.");
        if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)) return AppKeysMcpModifiers.None;
        var modifiers = AppKeysMcpModifiers.None;
        foreach (var part in trimmed.Split(['+', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
            modifiers |= ModifierNames.TryGetValue(part, out var modifier) ? modifier
                : throw new McpException($"freeWith names modifiers: Ctrl, Alt, Shift and Win, joined with +, such as Ctrl+Shift; or none for keys alone. '{part}' is not one.");
        return modifiers;
    }
}
