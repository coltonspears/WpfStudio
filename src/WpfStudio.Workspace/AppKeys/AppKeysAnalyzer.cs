using System.Globalization;
using Markup = WpfStudio.Workspace.Xaml.XamlAccessibility;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>
/// Puts the scans of one project's files together: code bindings join the window their class is the code of, views join the
/// windows that show them, <c>CommandBinding</c>s bring in their command's gestures, and the problems that need more than one
/// row are found: a gesture bound twice, a menu text that matches nothing or contradicts its command, and a binding a control
/// in its scope handles first.
/// </summary>
internal sealed class AppKeysAnalyzer
{
    private readonly string _project;
    private readonly bool _forProblems;
    private readonly Dictionary<string, AppKeysFileScan> _xamlByClass = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AppKeysRoot> _roots = new(StringComparer.Ordinal);
    private readonly List<AppKeysBinding> _rows = [];
    private readonly List<AppKeysFinding> _findings = [];
    private readonly Dictionary<string, List<AppKeysCommandGesture>> _definitions = new(StringComparer.Ordinal);

    private AppKeysAnalyzer(string project, bool forProblems) => (_project, _forProblems) = (project, forProblems);

    public IReadOnlyList<AppKeysBinding> Rows => _rows;
    public IReadOnlyList<AppKeysFinding> Findings => _findings;
    public IEnumerable<AppKeysRoot> Roots => _roots.Values;

    /// <summary>The problems of one XAML file on its own, as Problems shows them: what the file proves without its code or other files.</summary>
    internal static IReadOnlyList<AppKeysFinding> ForFile(AppKeysFileScan scan, CancellationToken token)
    {
        var analyzer = new AppKeysAnalyzer("", forProblems: true);
        analyzer.Run([scan], [], token);
        return analyzer._findings;
    }

    internal static AppKeysAnalyzer ForProject(string project, IReadOnlyList<AppKeysFileScan> xaml, IReadOnlyList<AppKeysFileScan> code, CancellationToken token)
    {
        var analyzer = new AppKeysAnalyzer(project, forProblems: false);
        analyzer.Run(xaml, code, token);
        return analyzer;
    }

    private void Run(IReadOnlyList<AppKeysFileScan> xaml, IReadOnlyList<AppKeysFileScan> code, CancellationToken token)
    {
        foreach (var scan in xaml)
            if (scan.ClassName is { } name) _xamlByClass.TryAdd(name, scan);
        BuildRoots(xaml, code);
        foreach (var scan in xaml)
        {
            _rows.AddRange(scan.Bindings.Select(row => row with { Project = _project }));
            _findings.AddRange(scan.Findings.Where(finding => !_forProblems || finding.Id != AppKeysRules.DuplicateAccessKey).Select(finding => finding with { Project = _project }));
        }
        foreach (var scan in code)
        {
            _rows.AddRange(scan.Bindings.Select(Placed));
            _findings.AddRange(scan.Findings.Select(finding => finding with { RootKey = Place(finding.RootKey).Key, Project = _project }));
            foreach (var gesture in scan.CommandGestures)
            {
                if (!_definitions.TryGetValue(gesture.CommandId, out var list)) _definitions[gesture.CommandId] = list = [];
                list.Add(gesture);
            }
        }
        token.ThrowIfCancellationRequested();
        AddCommandRows(xaml, code);
        token.ThrowIfCancellationRequested();
        BoundTwice();
        MenuTexts();
        Shadowed();
    }

    // ------------------------------------------------------------------ Roots

    /// <summary>The root a "code:Class" key stands for: the XAML file whose x:Class it is, or the class itself.</summary>
    private (string Key, string Name) Place(string rootKey)
    {
        if (!rootKey.StartsWith("code:", StringComparison.Ordinal)) return (rootKey, _roots.TryGetValue(rootKey, out var known) ? known.Name : rootKey);
        var type = rootKey["code:".Length..];
        return _xamlByClass.TryGetValue(type, out var scan) ? (scan.Path, scan.RootName) : (rootKey, type[(type.LastIndexOf('.') + 1)..]);
    }

    private AppKeysBinding Placed(AppKeysBinding row)
    {
        var (key, name) = Place(row.RootKey);
        return row with { RootKey = key, Root = row.RootKey.StartsWith("class:", StringComparison.Ordinal) ? row.Root : name, Project = _project };
    }

    private void BuildRoots(IReadOnlyList<AppKeysFileScan> xaml, IReadOnlyList<AppKeysFileScan> code)
    {
        var byName = xaml.GroupBy(scan => scan.RootName, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var handling = code.SelectMany(scan => scan.ClassesHandlingKeys).ToHashSet(StringComparer.Ordinal);
        // The views each window shows, followed through the views they show in turn.
        var contains = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var scan in xaml)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<AppKeysFileScan>([scan]);
            while (queue.Count > 0 && found.Count < 256)
                foreach (var used in queue.Dequeue().Uses)
                    if (byName.TryGetValue(used, out var views))
                        foreach (var view in views)
                            if (!view.Path.Equals(scan.Path, StringComparison.OrdinalIgnoreCase) && found.Add(view.Path)) queue.Enqueue(view);
            contains[scan.Path] = found;
        }
        var byPath = xaml.ToDictionary(scan => scan.Path, StringComparer.OrdinalIgnoreCase);
        var classRoots = code.SelectMany(scan => scan.Bindings).Select(row => row.RootKey).Where(key => key.StartsWith("class:", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToList();
        foreach (var scan in xaml)
        {
            var inside = contains[scan.Path];
            var around = contains.Where(pair => pair.Value.Contains(scan.Path)).Select(pair => pair.Key);
            var controls = scan.Controls.Concat(inside.SelectMany(path => byPath[path].Controls)).Distinct().ToList();
            _roots[scan.Path] = new(scan.Path, scan.RootName, scan.RootKind, scan.Path, _project)
            {
                Related = [.. inside, .. around, .. classRoots], Controls = controls,
                HandlesKeysInCode = scan.HandlesKeys || scan.ClassName is { } name && handling.Contains(name),
            };
        }
        foreach (var scan in code)
            foreach (var key in scan.Bindings.Select(row => row.RootKey)
                .Concat(scan.CommandGestures.Where(gesture => gesture.CodeClass is not null).Select(gesture => "code:" + gesture.CodeClass)).Distinct(StringComparer.Ordinal))
            {
                var (placed, name) = Place(key);
                if (_roots.ContainsKey(placed)) continue;
                var kind = placed.StartsWith("class:", StringComparison.Ordinal) ? "class binding" : "code";
                var shown = placed.StartsWith("class:", StringComparison.Ordinal) ? "every " + placed["class:".Length..] : name;
                _roots[placed] = new(placed, shown, kind, scan.Path, _project) { Related = classRoots.Where(other => other != placed).ToList(), HandlesKeysInCode = handling.Contains(placed["code:".Length..]) };
            }
    }

    private HashSet<string> Around(string rootKey)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootKey };
        if (_roots.TryGetValue(rootKey, out var root)) keys.UnionWith(root.Related);
        return keys;
    }

    // ------------------------------------------------------------------ Command gestures

    /// <summary>
    /// A command's gestures work where a CommandBinding for it is on the focus route, so each CommandBinding of a built-in command
    /// with gestures, or of a command the code gives gestures, adds rows at its place. A command whose gestures no CommandBinding
    /// of the project takes up is listed where its gestures are written.
    /// </summary>
    private void AddCommandRows(IReadOnlyList<AppKeysFileScan> xaml, IReadOnlyList<AppKeysFileScan> code)
    {
        var uses = xaml.SelectMany(scan => scan.CommandBindings.Select(use => (Use: use, Root: (scan.Path, scan.RootName))))
            .Concat(code.SelectMany(scan => scan.CommandBindings.Select(use => (Use: use, Root: Place("code:" + use.CodeClass))))).ToList();
        var bound = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (use, (rootKey, rootName)) in uses)
        {
            // A built-in command keeps its own gestures and gains those the code adds, as ApplicationCommands.Save.InputGestures.Add does.
            var gestures = new List<(AppKeysKind Kind, AppKeysGesture? Gesture, string Text)>();
            if (AppKeysBuiltIns.IsBuiltIn(use.CommandId))
                gestures.AddRange(AppKeysBuiltIns.GesturesOf(use.CommandId).Select(gesture => (AppKeysKind.BuiltIn, (AppKeysGesture?)gesture, gesture.Display)));
            if (_definitions.TryGetValue(use.CommandId, out var defined))
                gestures.AddRange(defined.Where(added => added.Gesture is null || !gestures.Any(known => known.Gesture == added.Gesture))
                    .Select(added => (AppKeysKind.CommandGesture, added.Gesture, added.GestureText)));
            foreach (var (kind, gesture, text) in gestures)
            {
                bound.Add(use.CommandId);
                _rows.Add(new()
                {
                    Kind = kind, Gesture = gesture, GestureText = text, Command = use.Command, CommandId = use.CommandId,
                    Path = use.Path, Line = use.Line, Column = use.Column, Start = use.Start, Length = use.Length, RootKey = rootKey, Root = rootName,
                    Scope = $"{rootName} (CommandBinding)", Project = _project,
                });
            }
        }
        foreach (var (id, gestures) in _definitions)
        {
            if (bound.Contains(id)) continue;
            foreach (var gesture in gestures)
            {
                var (rootKey, rootName) = Place("code:" + gesture.CodeClass);
                _rows.Add(new()
                {
                    Kind = AppKeysKind.CommandGesture, Gesture = gesture.Gesture, GestureText = gesture.GestureText, Command = id.Length == 0 ? "set in code" : id, CommandId = id,
                    Path = gesture.Path, Line = gesture.Line, Column = gesture.Column, Start = gesture.Start, Length = gesture.Length, RootKey = rootKey, Root = rootName,
                    Scope = id.Length == 0 ? $"{rootName} (code)" : "where a CommandBinding for it is (none in this project)", Project = _project,
                });
            }
        }
    }

    /// <summary>The gestures a command carries: a built-in one's (with the text editor's for EditingCommands) and those the code gives it.</summary>
    private List<AppKeysGesture> GesturesOf(string command)
    {
        List<AppKeysGesture> gestures = AppKeysBuiltIns.IsBuiltIn(command) ? [.. AppKeysBuiltIns.GesturesOf(command, inTextControls: true)] : [];
        if (_definitions.TryGetValue(command, out var defined)) gestures.AddRange(defined.Where(gesture => gesture.Gesture is not null).Select(gesture => gesture.Gesture!));
        return gestures;
    }

    // ------------------------------------------------------------------ Findings

    private static bool Binds(AppKeysBinding row) => row.Kind is AppKeysKind.KeyBinding or AppKeysKind.MouseBinding && row.Gesture is { Key: not 0 };

    private void BoundTwice()
    {
        foreach (var group in _rows.Where(Binds).GroupBy(row => (row.RootKey, row.Gesture)))
        {
            var rows = group.OrderBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Start).ToList();
            if (rows.Count < 2) continue;
            var first = rows[0];
            foreach (var row in rows.Skip(1))
            {
                var display = row.Gesture!.Display;
                var where = Where(first, row);
                if (SameCollection(first, row))
                    Report(row, AppKeysRules.BoundTwice, "Warning", $"{display} is bound twice in the same InputBindings (also {where}): only one of them runs.",
                        "Remove one of them, or give one another gesture.");
                else if (first.CommandId.Length == 0 || first.CommandId != row.CommandId)
                    Report(row, AppKeysRules.BoundTwice, "Warning",
                        $"{display} is also bound {where} ({first.Command}): which of the two runs depends on where the focus is.",
                        "Keep one binding per gesture in a window, unless the inner one is meant to win while the focus is inside it.");
            }
        }

        static bool SameCollection(AppKeysBinding a, AppKeysBinding b) =>
            a.Path.Equals(b.Path, StringComparison.OrdinalIgnoreCase) && a.Owner != 0 && a.Owner == b.Owner
            || a.OwnerIsRoot && b.OwnerIsRoot && a.RootKey == b.RootKey && (a.CodeClass is not null || b.CodeClass is not null);
    }

    /// <summary>"on line 12", or "on line 12 of MainWindow.xaml.cs" when it is in another file.</summary>
    private static string Where(AppKeysBinding first, AppKeysBinding row)
    {
        var line = "on line " + first.Line.ToString(CultureInfo.InvariantCulture);
        return first.Path.Equals(row.Path, StringComparison.OrdinalIgnoreCase) ? line : $"{line} of {System.IO.Path.GetFileName(first.Path)}";
    }

    private void MenuTexts()
    {
        foreach (var menu in _rows.Where(row => row.Kind == AppKeysKind.MenuText && row.Gesture is not null).ToList())
        {
            var gesture = menu.Gesture!;
            var display = gesture.Display;
            var scope = _forProblems ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { menu.RootKey } : Around(menu.RootKey);
            var found = _rows.Where(row => row.Kind is AppKeysKind.KeyBinding or AppKeysKind.MouseBinding or AppKeysKind.BuiltIn or AppKeysKind.CommandGesture
                && row.Gesture == gesture && scope.Contains(row.RootKey)).ToList();
            var command = menu.CommandId;
            var gestures = command.Length == 0 ? [] : GesturesOf(command);
            if (gestures.Count > 0)
            {
                if (gestures.Contains(gesture) || found.Any(row => row.CommandId == command)) continue;
                var own = string.Join(" or ", gestures.Select(item => item.Display));
                Report(menu, AppKeysRules.Contradicts, "Warning", $"The menu shows {display}, but {command} has {own}: the menu names keys that do not run it.",
                    $"Show {gestures[0].Display}, or leave InputGestureText out so the menu shows the command's own gesture.");
                continue;
            }
            if (command.Length > 0 && found.Any(row => row.CommandId == command)) continue;
            if (command.Length > 0 && found.Count > 0 && found.All(row => Comparable(row.CommandId, command)))
            {
                Report(menu, AppKeysRules.Contradicts, "Warning", $"The menu shows {display}, but here {display} runs {found[0].Command}, not {MenuCommand(menu)}.",
                    $"Bind {display} to the menu's command, or show the gesture of the command it runs.");
                continue;
            }
            if (_forProblems || found.Count > 0) continue;
            var handled = _roots.TryGetValue(menu.RootKey, out var root) && root.HandlesKeysInCode;
            Report(menu, AppKeysRules.TextOnly, handled ? "Info" : "Warning",
                $"The menu shows {display}, but nothing in {menu.Root} binds it: the text only shows, and pressing {display} does nothing"
                + (handled ? ", unless a KeyDown handler here acts on it." : "."),
                $"Add <KeyBinding Gesture=\"{display}\" Command=\"…\"/> to the window's InputBindings, or give the menu item a command whose gesture is {display}.");
        }
    }

    /// <summary>
    /// Whether two commands can be told apart: two binding paths, or two routed commands. A binding path and a command a C# line
    /// names may be the same object, so they are never said to differ.
    /// </summary>
    private static bool Comparable(string a, string b) =>
        a.Length > 0 && b.Length > 0 && (a.StartsWith("Binding:", StringComparison.Ordinal) && b.StartsWith("Binding:", StringComparison.Ordinal)
            || !a.Contains(':', StringComparison.Ordinal) && !b.Contains(':', StringComparison.Ordinal));

    private static string MenuCommand(AppKeysBinding menu)
    {
        var at = menu.Command.IndexOf(" · ", StringComparison.Ordinal);
        return at < 0 ? menu.Command : menu.Command[(at + 3)..];
    }

    private void Shadowed()
    {
        foreach (var row in _rows.Where(row => row.Kind == AppKeysKind.KeyBinding && row.Gesture is { Key: not 0 }).ToList())
        {
            IEnumerable<AppKeysControl> controls = row.Inside;
            if (row.OwnerIsRoot && _roots.TryGetValue(row.RootKey, out var root)) controls = controls.Concat(_forProblems ? [] : root.Controls);
            foreach (var control in controls)
            {
                if (AppKeysBuiltIns.Handles(control.Kind, row.Gesture!, control.Editable) is not { } does) continue;
                var display = row.Gesture!.Display;
                Report(row, AppKeysRules.Shadowed, "Warning",
                    $"While a {Markup.Words(control.Kind)}{(control.Editable ? " that can be typed in" : "")} in {row.Root} has focus it handles {display} itself ({does}), so this binding does not run then.",
                    "Choose a gesture that control leaves alone, such as one with Ctrl+Shift or a function key.");
                break;
            }
        }
    }

    private void Report(AppKeysBinding row, string id, string severity, string message, string hint) =>
        _findings.Add(new(id, severity, message, hint, row.Path, row.Line, row.Column, row.Start, Math.Max(1, row.Length))
        {
            RootKey = row.RootKey, Project = _project, GestureText = row.GestureText,
        });
}
