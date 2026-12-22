using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Keymap;

namespace WpfStudio.App.Features.Keymap;

/// <summary>One shortcut of a row, as key caps per stroke ("Ctrl+K", "Ctrl+C") with a button that removes it.</summary>
public sealed record ShortcutChip(string CommandId, Shortcut Shortcut, bool IsFixed)
{
    public string Text => Shortcut.ToString();
    public IReadOnlyList<string> Strokes => Shortcut.Second is { } second ? [Shortcut.First.ToString(), second.ToString()] : [Shortcut.First.ToString()];
    public bool CanRemove => !IsFixed;
}

/// <summary>A command on Settings › Keyboard shortcuts: its name, its shortcuts now, and the recorder while it records.</summary>
public sealed partial class KeymapRowViewModel(string id, string name, string category, bool isFixed) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Category { get; } = category;
    /// <summary>A key the code editor handles itself; listed so it can be found, but not changed here.</summary>
    public bool IsFixed { get; } = isFixed;
    public bool CanChange => !IsFixed;

    [ObservableProperty]
    public partial IReadOnlyList<ShortcutChip> Shortcuts { get; set; } = [];

    [ObservableProperty]
    public partial bool IsChanged { get; set; }

    /// <summary>Other commands that answer to this row's shortcuts, named; empty when there are none.</summary>
    [ObservableProperty]
    public partial string Conflict { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsRecording { get; set; }

    public bool IsIdle => !IsRecording;

    /// <summary>What the recorder says: press keys, the first key of a chord waiting, or why a shortcut cannot be used.</summary>
    [ObservableProperty]
    public partial string RecordingText { get; set; } = "";

    /// <summary>A recorded shortcut that another command already has, or that would end one of this command's own, waiting for Reassign (or Replace) or Cancel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCandidate))]
    public partial Shortcut? Candidate { get; set; }

    public bool HasCandidate => Candidate is not null;

    [ObservableProperty]
    public partial string AcceptText { get; set; } = "Reassign";

    public bool Matches(string filter) => filter.Length == 0 || Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || Category.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || Shortcuts.Any(chip => chip.Text.Contains(filter, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Settings › Keyboard shortcuts: every command with a shortcut, filtered by name, menu or keys. Record captures the next
/// stroke, or two strokes for a chord (the first stroke with Ctrl or Alt waits <see cref="RecordPause"/> for a second);
/// a shortcut another command has is shown with that command's name and a choice to reassign it. Each change is saved
/// to keymap.json and applied to the window at once.
/// </summary>
public sealed partial class KeyboardShortcutsViewModel : ObservableObject
{
    private readonly KeymapService _keymap;
    private readonly IReadOnlyList<(string Name, string Category, Shortcut Shortcut)> _fixed;
    private readonly Func<string, string, Task<bool>> _confirm;
    private List<KeymapRowViewModel> _all = [];
    // The editor's keys that no command of the keymap has by default (F12 is listed there and as Go to definition).
    private IReadOnlyList<(string Name, string Category, Shortcut Shortcut)> _editorKeys = [];
    private KeyStroke? _pendingFirst;
    private int _recordVersion;

    /// <param name="fixedKeys">Keys the code editor handles itself, shown read-only and checked for conflicts.</param>
    /// <param name="confirm">Asks a yes-or-no question (title, message), before Reset all.</param>
    public KeyboardShortcutsViewModel(KeymapService keymap, IEnumerable<(string Name, string Category, string Shortcut)> fixedKeys, Func<string, string, Task<bool>> confirm)
    {
        _keymap = keymap;
        _confirm = confirm;
        _fixed = [.. fixedKeys.Select(key => (key.Name, key.Category, Shortcut: Shortcut.Parse(key.Shortcut))).Where(key => key.Shortcut is not null).Select(key => (key.Name, key.Category, key.Shortcut!))];
        keymap.Changed += Refresh;
        Refresh();
    }

    /// <summary>How long the first key of a possible chord waits for a second before it is taken as a one-key shortcut.</summary>
    public TimeSpan RecordPause { get; set; } = TimeSpan.FromSeconds(1.2);

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ApplyFilter();

    [ObservableProperty]
    public partial IReadOnlyList<KeymapRowViewModel> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasChanges { get; private set; }

    /// <summary>Why keymap.json could not be read, or the last save failed; empty when all is well.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    public KeymapRowViewModel? Recording { get; private set; }
    public string FilePath => _keymap.FilePath;

    private void Refresh()
    {
        var map = _keymap.Map;
        var ids = map.Commands;
        bool rebuilt = false;
        if (_all.Count == 0 || _all.Count(row => !row.IsFixed) != ids.Count || !_all.Where(row => !row.IsFixed).Select(row => row.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids))
        {
            CancelRecording();
            _editorKeys = [.. _fixed.Where(key => !ids.Any(id => map.Defaults(id).Contains(key.Shortcut)))];
            _all = [.. ids.Select(id => ShortcutCatalog.Describe(id)).Select(command => new KeymapRowViewModel(command.Id, command.Name, command.Category, isFixed: false))
                .Concat(_editorKeys.Select((key, index) => new KeymapRowViewModel("Editor key " + index, key.Name, key.Category, isFixed: true) { Shortcuts = [new ShortcutChip("", key.Shortcut, IsFixed: true)] }))
                .OrderBy(row => row.Category, StringComparer.CurrentCulture).ThenBy(row => row.Name, StringComparer.CurrentCulture)];
            rebuilt = true;
        }
        foreach (var row in _all.Where(row => !row.IsFixed))
        {
            row.Shortcuts = [.. map.Current(row.Id).Select(shortcut => new ShortcutChip(row.Id, shortcut, IsFixed: false))];
            row.IsChanged = map.IsChanged(row.Id);
            row.Conflict = ConflictText(row.Id, map.Current(row.Id));
        }
        HasChanges = map.HasChanges;
        if (_keymap.LoadProblem is { } problem) Problem = problem;
        // Rows change in place otherwise: a new list would scroll the page back to the top after every change.
        if (rebuilt) ApplyFilter();
    }

    private void ApplyFilter()
    {
        var filter = Filter.Trim();
        Rows = [.. _all.Where(row => row.Matches(filter))];
    }

    // "Ctrl+S is also Save (File)." for every shortcut of the row another command has, the editor's own keys included,
    // and "Ctrl+K and Ctrl+K, Ctrl+C start with the same key." for two of the row's own that cannot both work.
    private string ConflictText(string id, IReadOnlyList<Shortcut> shortcuts)
    {
        var parts = shortcuts.SelectMany(shortcut => Conflicts(id, shortcut).Select(name => $"{shortcut} is also {name}"))
            .Concat(shortcuts.Where(shortcut => !shortcut.IsChord).SelectMany(shortcut => OwnConflicts(id, shortcut).Select(own => $"{shortcut} and {own} start with the same key")))
            .Distinct().ToList();
        return parts.Count == 0 ? "" : string.Join("; ", parts) + ".";
    }

    // Other commands and the editor's keys; the command's own colliding shortcuts are named apart, by their keys.
    private IEnumerable<string> Conflicts(string id, Shortcut shortcut) =>
        KeymapConflicts(id, shortcut).Where(conflict => conflict.CommandId != id).Select(conflict => Describe(conflict.CommandId)).Concat(FixedConflicts(shortcut).Select(key => key.Name + " (code editor)"));

    private IEnumerable<Shortcut> OwnConflicts(string id, Shortcut shortcut) => KeymapConflicts(id, shortcut).Where(conflict => conflict.CommandId == id).Select(conflict => conflict.Shortcut);

    private IEnumerable<ShortcutConflict> KeymapConflicts(string id, Shortcut shortcut) => _keymap.Map.ConflictsWith(id, shortcut);
    private IEnumerable<(string Name, string Category, Shortcut Shortcut)> FixedConflicts(Shortcut shortcut) => _editorKeys.Where(key => ShortcutMap.Collide(key.Shortcut, shortcut));

    private static string Describe(string id)
    {
        var command = ShortcutCatalog.Describe(id);
        return $"{command.Name} ({command.Category})";
    }

    [RelayCommand]
    private void Record(KeymapRowViewModel? row)
    {
        if (row is null || row.IsFixed) return;
        CancelRecording();
        Recording = row;
        row.IsRecording = true;
        row.RecordingText = "Press the new shortcut. Esc cancels.";
    }

    [RelayCommand]
    public void CancelRecording()
    {
        _recordVersion++;
        _pendingFirst = null;
        if (Recording is not { } row) return;
        row.IsRecording = false;
        row.Candidate = null;
        row.RecordingText = "";
        Recording = null;
    }

    /// <summary>
    /// A key pressed while recording. A stroke with Ctrl or Alt may start a chord, so it waits for a second stroke
    /// (or the pause); any other stroke, or the second one, makes the shortcut. Esc on its own cancels.
    /// </summary>
    /// <param name="isRepeat">The key is held down and repeats: ignored, or holding Ctrl+Alt+S past the keyboard's repeat
    /// delay would record Ctrl+Alt+S, Ctrl+Alt+S. The view still keeps the repeat from the window.</param>
    public void RecordStroke(KeyStroke stroke, bool isRepeat = false)
    {
        if (Recording is not { } row || stroke.IsModifierKey || isRepeat) return;
        if (stroke.Key == "Escape" && stroke.Modifiers == KeyModifiers.None)
        {
            CancelRecording();
            return;
        }
        if (row.HasCandidate) return;
        if (_pendingFirst is { } first)
        {
            Propose(row, new Shortcut(first, stroke));
            return;
        }
        if (!stroke.HasCommandModifier)
        {
            Propose(row, new Shortcut(stroke));
            return;
        }
        _pendingFirst = stroke;
        row.RecordingText = $"{stroke}, …  Press a second key for a two-key shortcut, or wait.";
        CommitAfterPauseAsync(++_recordVersion).Forget(ReportFault);
    }

    private async Task CommitAfterPauseAsync(int version)
    {
        await Task.Delay(RecordPause);
        if (version == _recordVersion) CommitPending();
    }

    /// <summary>Takes the waiting first stroke as a one-key shortcut, as the pause does.</summary>
    public void CommitPending()
    {
        if (Recording is not { } row || _pendingFirst is not { } first) return;
        Propose(row, new Shortcut(first));
    }

    private void Propose(KeymapRowViewModel row, Shortcut shortcut)
    {
        _recordVersion++;
        _pendingFirst = null;
        if (shortcut.Problem() is { } problem)
        {
            row.RecordingText = problem + " Try again, or press Esc.";
            return;
        }
        if (_keymap.Map.Current(row.Id).Contains(shortcut))
        {
            CancelRecording();
            return;
        }
        var others = Conflicts(row.Id, shortcut).ToList();
        var own = OwnConflicts(row.Id, shortcut).ToList();
        if (others.Count == 0 && own.Count == 0)
        {
            CancelRecording();
            ChangeAsync(map => map.Add(row.Id, shortcut)).Forget(ReportFault);
            return;
        }
        row.Candidate = shortcut;
        bool takesFromCommands = KeymapConflicts(row.Id, shortcut).Any(conflict => conflict.CommandId != row.Id);
        row.AcceptText = takesFromCommands ? "Reassign" : own.Count > 0 ? "Replace" : "Use anyway";
        // Its own shortcuts that share the first key go when this one comes: one would wait for a second key, the other never run.
        var loses = own.Count == 0 ? "" : $"{row.Name} would lose its {string.Join(" and ", own)}, {(own.Count == 1 ? "which starts" : "which start")} with the same key. ";
        row.RecordingText = (others.Count == 0 ? "" : $"{shortcut} is already {string.Join(" and ", others)}. ") + loses
            + (takesFromCommands ? $"Reassign it to {row.Name}?" : own.Count > 0 ? $"Use {shortcut} instead?" : "The code editor keeps its own key where it has focus.");
    }

    /// <summary>Gives the recorded shortcut to the recording row, taking it from the commands it conflicts with, the row's own included.</summary>
    [RelayCommand]
    private Task AcceptAsync()
    {
        if (Recording is not { Candidate: { } shortcut } row) return Task.CompletedTask;
        CancelRecording();
        return ChangeAsync(map => map.Reassign(row.Id, shortcut));
    }

    [RelayCommand]
    private Task RemoveAsync(ShortcutChip? chip) => chip is null || chip.IsFixed ? Task.CompletedTask : ChangeAsync(map => map.Remove(chip.CommandId, chip.Shortcut));

    [RelayCommand]
    private Task ResetAsync(KeymapRowViewModel? row) => row is null || row.IsFixed ? Task.CompletedTask : ChangeAsync(map => map.Reset(row.Id));

    [RelayCommand]
    private async Task ResetAllAsync()
    {
        if (!HasChanges) return;
        if (!await _confirm("Reset all shortcuts", "Every shortcut you changed goes back to its default. Reset them all?")) return;
        CancelRecording();
        await ChangeAsync(map => map.ResetAll());
    }

    private async Task ChangeAsync(Action<ShortcutMap> change)
    {
        try
        {
            await _keymap.ChangeAsync(change);
            Problem = "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Problem = $"The change works until WpfStudio closes, but it could not be saved to {_keymap.FilePath}: {exception.Message}";
        }
    }

    private void ReportFault(Exception exception) => Problem = exception.Message;
}
