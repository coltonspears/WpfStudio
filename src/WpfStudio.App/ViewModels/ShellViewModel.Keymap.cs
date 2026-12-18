using WpfStudio.App.Features.Keymap;
using WpfStudio.Core.Keymap;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The keymap: the shortcuts in use (the window applies them when it loads), the Keyboard shortcuts settings page, the
/// status-bar line while a two-key shortcut waits for its second key, and palette shortcut texts that follow changes.
/// </summary>
public sealed partial class ShellViewModel
{
    private KeymapService? _keymap;
    private KeyboardShortcutsViewModel? _keyboardShortcuts;
    private string? _chordWaitStatus, _statusBeforeChord;

    /// <summary>Made on first use, which is when the window loads; keymap.json is read then, off the UI thread.</summary>
    public KeymapService Keymap => _keymap ??= CreateKeymap();

    /// <summary>Settings › Keyboard shortcuts. Made when the page is first shown.</summary>
    public KeyboardShortcutsViewModel KeyboardShortcuts => _keyboardShortcuts ??=
        new(Keymap, EditorShortcuts().Select(entry => (entry.Label, entry.Category, entry.Shortcut)), _dialogs.ConfirmAsync);

    private KeymapService CreateKeymap()
    {
        var keymap = new KeymapService(new KeymapStore(DataFolder));
        keymap.StatusReported += status => Status = status;
        keymap.ChordStepped += ShowChordStep;
        return keymap;
    }

    // As Visual Studio does: "Ctrl+K was pressed. Waiting for the second key…", then the old status back, or why nothing ran.
    private void ShowChordStep(ChordStep step)
    {
        switch (step.Outcome)
        {
            case ChordOutcome.Armed:
                if (Status != _chordWaitStatus) _statusBeforeChord = Status;
                Status = _chordWaitStatus = step.Pending + " was pressed. Waiting for the second key…";
                break;
            case ChordOutcome.Completed or ChordOutcome.TimedOut when Status == _chordWaitStatus:
                Status = _statusBeforeChord ?? "Ready";
                break;
            case ChordOutcome.Cancelled when Status == _chordWaitStatus:
                Status = step.Pending + " is not a shortcut";
                break;
        }
    }

    /// <summary>
    /// The palette writes each command's shortcut as it is by default. For a command whose shortcuts were changed, the
    /// text becomes its first shortcut now (or none). Entries are matched by their default shortcut, which names one command.
    /// </summary>
    private IEnumerable<PaletteEntry> WithKeymapShortcuts(IEnumerable<PaletteEntry> entries)
    {
        if (_keymap is not { Map: { HasChanges: true } map }) return entries;
        var byDefault = new Dictionary<Shortcut, string>();
        foreach (var id in map.Commands)
            foreach (var shortcut in map.Defaults(id)) byDefault.TryAdd(shortcut, id);
        return entries.Select(entry => entry.HasShortcut && Shortcut.Parse(entry.Shortcut) is { } shortcut && byDefault.TryGetValue(shortcut, out var id) && map.IsChanged(id)
            ? entry with { Shortcut = map.Current(id).FirstOrDefault()?.ToString() ?? "" } : entry);
    }
}
