using System.Diagnostics;
using WpfStudio.App.Features.Keymap;
using WpfStudio.Core.Keymap;

namespace WpfStudio.Shell.Tests;

/// <summary>Settings › Keyboard shortcuts: recording one key and two-key chords, conflicts with a choice to reassign, removing, resetting, and keymap.json.</summary>
public sealed class KeyboardShortcutsViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-keymap-" + Guid.NewGuid().ToString("N"));

    public KeyboardShortcutsViewModelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static Shortcut S(string text) => Shortcut.Parse(text) ?? throw new ArgumentException(text);
    private static KeyStroke K(string text) => S(text).First;

    private async Task<(KeymapService Keymap, KeyboardShortcutsViewModel Page)> CreateAsync(Func<string, string, Task<bool>>? confirm = null)
    {
        var keymap = new KeymapService(new KeymapStore(_root));
        keymap.SetDefaults(
        [
            KeyValuePair.Create("SaveCommand", (IReadOnlyList<Shortcut>)[S("Ctrl+S")]),
            KeyValuePair.Create("FormatCommand", (IReadOnlyList<Shortcut>)[S("Ctrl+Shift+F"), S("Ctrl+K, Ctrl+D")]),
            KeyValuePair.Create(ShortcutCatalog.CommentSelection, (IReadOnlyList<Shortcut>)[S("Ctrl+K, Ctrl+C")]),
        ]);
        await keymap.LoadAsync();
        var page = new KeyboardShortcutsViewModel(keymap, [("Duplicate the line or selection", "Editor", "Ctrl+D")], confirm ?? ((_, _) => Task.FromResult(true)))
        {
            // The tests finish a pending first key themselves.
            RecordPause = Timeout.InfiniteTimeSpan,
        };
        return (keymap, page);
    }

    private static KeymapRowViewModel Row(KeyboardShortcutsViewModel page, string name) => page.Rows.Single(row => row.Name == name);

    private string KeymapFile => Path.Combine(_root, KeymapStore.FileName);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(30), "The condition did not become true in time.");
            await Task.Delay(20);
        }
    }

    /// <summary>The keymap file's text, or null while there is none to read. The page saves in the background, and a read that meets
    /// the file while it is being written fails; that is "not saved yet", not an error.</summary>
    private string? SavedText()
    {
        try
        {
            return File.Exists(KeymapFile) ? File.ReadAllText(KeymapFile) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Waits until the saved keymap holds <paramref name="expected"/> and returns the text that did.</summary>
    private async Task<string> SavedTextAsync(string expected)
    {
        string? text = null;
        await WaitForAsync(() => (text = SavedText())?.Contains(expected, StringComparison.Ordinal) == true);
        return text!;
    }

    [Fact]
    public async Task ListsEveryCommandWithItsShortcutsAndFilters()
    {
        var (_, page) = await CreateAsync();
        Assert.Equal(["Format document", "Comment selection", "Duplicate the line or selection", "Save"], page.Rows.Select(row => row.Name));
        var format = Row(page, "Format document");
        Assert.Equal(["Ctrl+Shift+F", "Ctrl+K, Ctrl+D"], format.Shortcuts.Select(chip => chip.Text));
        Assert.Equal(["Ctrl+K", "Ctrl+D"], format.Shortcuts[1].Strokes);
        Assert.False(format.IsChanged);
        Assert.True(Row(page, "Duplicate the line or selection").IsFixed);
        Assert.False(page.HasChanges);

        page.Filter = "ctrl+k";
        Assert.Equal(["Format document", "Comment selection"], page.Rows.Select(row => row.Name));
        page.Filter = "save";
        Assert.Equal("Save", Assert.Single(page.Rows).Name);
        page.Filter = "";
        Assert.Equal(4, page.Rows.Count);
    }

    [Fact]
    public async Task RecordsAOneKeyShortcutAndSavesIt()
    {
        var (keymap, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        Assert.True(save.IsRecording);
        Assert.Contains("Press the new shortcut", save.RecordingText);

        // A function key cannot start a chord: it is the shortcut at once.
        page.RecordStroke(K("F6"));
        Assert.False(save.IsRecording);
        Assert.Equal(["Ctrl+S", "F6"], save.Shortcuts.Select(chip => chip.Text));
        Assert.True(save.IsChanged);
        Assert.True(page.HasChanges);
        Assert.Equal("SaveCommand", keymap.Map.CommandFor(S("F6")));
        Assert.Contains("\"F6\"", await SavedTextAsync("F6"));

        await page.ResetCommand.ExecuteAsync(save);
        Assert.Equal(["Ctrl+S"], save.Shortcuts.Select(chip => chip.Text));
        Assert.False(save.IsChanged);
        Assert.DoesNotContain("SaveCommand", await SavedTextAsync("{"));
    }

    [Fact]
    public async Task RecordsATwoKeyChordOrTakesTheFirstKeyAloneAfterThePause()
    {
        var (_, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(new KeyStroke("LeftCtrl", KeyModifiers.Control));
        page.RecordStroke(K("Ctrl+R"));
        Assert.True(save.IsRecording);
        Assert.Contains("Ctrl+R, …", save.RecordingText);
        page.RecordStroke(K("Ctrl+W"));
        Assert.False(save.IsRecording);
        Assert.Contains("Ctrl+R, Ctrl+W", save.Shortcuts.Select(chip => chip.Text));

        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Ctrl+Alt+F11"));
        Assert.True(save.IsRecording);
        page.CommitPending();
        Assert.False(save.IsRecording);
        Assert.Contains("Ctrl+Alt+F11", save.Shortcuts.Select(chip => chip.Text));
        await SavedTextAsync("Ctrl+Alt+F11");
    }

    [Fact]
    public async Task AHeldKeyThatRepeatsIsNotASecondKey()
    {
        var (_, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Ctrl+Alt+S"));
        page.RecordStroke(K("Ctrl+Alt+S"), isRepeat: true);
        page.RecordStroke(K("Ctrl+Alt+S"), isRepeat: true);
        Assert.True(save.IsRecording);
        Assert.Contains("Ctrl+Alt+S, …", save.RecordingText);
        page.CommitPending();
        Assert.False(save.IsRecording);
        Assert.Equal(["Ctrl+S", "Ctrl+Alt+S"], save.Shortcuts.Select(chip => chip.Text));
    }

    [Fact]
    public async Task AShortcutThatWouldEndOneOfTheCommandsOwnIsNamedAndReplacesIt()
    {
        var (keymap, page) = await CreateAsync();
        var comment = Row(page, "Comment selection");
        var format = Row(page, "Format document");
        page.RecordCommand.Execute(comment);
        page.RecordStroke(K("Ctrl+K"));
        page.CommitPending();
        Assert.Equal(S("Ctrl+K"), comment.Candidate);
        Assert.Contains("Format document (Code)", comment.RecordingText);
        Assert.Contains("Comment selection would lose its Ctrl+K, Ctrl+C", comment.RecordingText);
        Assert.Equal("Reassign", comment.AcceptText);
        await page.AcceptCommand.ExecuteAsync(null);
        Assert.Equal(["Ctrl+K"], comment.Shortcuts.Select(chip => chip.Text));
        Assert.Equal(["Ctrl+Shift+F"], format.Shortcuts.Select(chip => chip.Text));
        Assert.Empty(keymap.Map.Conflicts(ShortcutCatalog.CommentSelection));

        // Only the command's own shortcut is in the way: it is named, and Replace swaps it.
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Ctrl+S"));
        page.RecordStroke(K("Ctrl+D"));
        Assert.Equal(S("Ctrl+S, Ctrl+D"), save.Candidate);
        Assert.Equal("Replace", save.AcceptText);
        Assert.Contains("Save would lose its Ctrl+S", save.RecordingText);
        await page.AcceptCommand.ExecuteAsync(null);
        Assert.Equal(["Ctrl+S, Ctrl+D"], save.Shortcuts.Select(chip => chip.Text));
        await page.ResetCommand.ExecuteAsync(save);
        Assert.Equal(["Ctrl+S"], save.Shortcuts.Select(chip => chip.Text));
    }

    [Fact]
    public async Task AShortcutThatWouldTypeIsRefusedAndEscCancels()
    {
        var (keymap, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Q"));
        Assert.True(save.IsRecording);
        Assert.Contains("would type a character", save.RecordingText);
        page.RecordStroke(new KeyStroke("Escape"));
        Assert.False(save.IsRecording);
        Assert.Equal(["Ctrl+S"], save.Shortcuts.Select(chip => chip.Text));
        Assert.False(keymap.Map.HasChanges);
    }

    [Fact]
    public async Task AConflictNamesTheOtherCommandAndReassignTakesTheShortcut()
    {
        var (keymap, page) = await CreateAsync();
        var format = Row(page, "Format document");
        var save = Row(page, "Save");
        page.RecordCommand.Execute(format);
        page.RecordStroke(K("Ctrl+S"));
        page.CommitPending();
        Assert.True(format.IsRecording);
        Assert.Equal(S("Ctrl+S"), format.Candidate);
        Assert.Contains("Save (File)", format.RecordingText);
        Assert.Equal("Reassign", format.AcceptText);
        // Keys are not read while the choice is on show.
        page.RecordStroke(K("F7"));
        Assert.Equal(S("Ctrl+S"), format.Candidate);

        await page.AcceptCommand.ExecuteAsync(null);
        Assert.False(format.IsRecording);
        Assert.Contains("Ctrl+S", format.Shortcuts.Select(chip => chip.Text));
        Assert.Empty(save.Shortcuts);
        Assert.True(save.IsChanged);
        Assert.Equal("FormatCommand", keymap.Map.CommandFor(S("Ctrl+S")));
        var saved = await SavedTextAsync("SaveCommand");
        Assert.Contains("\"SaveCommand\": []", saved);
    }

    [Fact]
    public async Task TheFirstKeyOfAChordConflictsAndCancelLeavesEverything()
    {
        var (keymap, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Ctrl+K"));
        page.CommitPending();
        Assert.Contains("Format document (Code)", save.RecordingText);
        Assert.Contains("Comment selection (Edit)", save.RecordingText);
        page.CancelRecordingCommand.Execute(null);
        Assert.False(save.IsRecording);
        Assert.Null(save.Candidate);
        Assert.False(keymap.Map.HasChanges);
    }

    [Fact]
    public async Task AKeyOfTheCodeEditorIsAWarningOnlyAndShowsOnTheRow()
    {
        var (_, page) = await CreateAsync();
        var save = Row(page, "Save");
        page.RecordCommand.Execute(save);
        page.RecordStroke(K("Ctrl+D"));
        page.CommitPending();
        Assert.Equal("Use anyway", save.AcceptText);
        Assert.Contains("Duplicate the line or selection (code editor)", save.RecordingText);
        await page.AcceptCommand.ExecuteAsync(null);
        Assert.Contains("Ctrl+D", save.Shortcuts.Select(chip => chip.Text));
        Assert.Contains("Ctrl+D is also Duplicate the line or selection (code editor)", save.Conflict);
    }

    [Fact]
    public async Task RemoveAndResetAllAskFirst()
    {
        var answers = new Queue<bool>([false, true]);
        var (keymap, page) = await CreateAsync((_, _) => Task.FromResult(answers.Dequeue()));
        var format = Row(page, "Format document");
        await page.RemoveCommand.ExecuteAsync(format.Shortcuts.Single(chip => chip.Shortcut.IsChord));
        Assert.Equal(["Ctrl+Shift+F"], format.Shortcuts.Select(chip => chip.Text));
        Assert.True(page.HasChanges);

        await page.ResetAllCommand.ExecuteAsync(null);
        Assert.True(keymap.Map.IsChanged("FormatCommand"));
        await page.ResetAllCommand.ExecuteAsync(null);
        Assert.False(page.HasChanges);
        Assert.Equal(2, format.Shortcuts.Count);
        Assert.Empty(answers);
    }

    [Fact]
    public async Task ThePaletteShowsAChangedShortcutAndTheStatusBarAChordsWait()
    {
        await using var test = new ShellTestContext();
        var keymap = test.Shell.Keymap;
        keymap.SetDefaults([KeyValuePair.Create("BuildCommand", (IReadOnlyList<Shortcut>)[S("Ctrl+Shift+B")]), KeyValuePair.Create("FormatCommand", (IReadOnlyList<Shortcut>)[S("Ctrl+K, Ctrl+D")])]);
        await keymap.ChangeAsync(map => map.Set("BuildCommand", [S("Ctrl+Alt+B")]));
        test.Shell.CommandPaletteCommand.Execute(null);
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Build" && entry.Shortcut == "Ctrl+Alt+B");
        // Commands whose shortcuts did not change keep the palette's own text.
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Switch view ⇄ view model" && entry.Shortcut == "F7");
        test.Shell.Palette.IsOpen = false;

        test.Shell.Status = "Saved";
        keymap.ReportChord(new ChordStep(ChordOutcome.Armed, Pending: "Ctrl+K"));
        Assert.Equal("Ctrl+K was pressed. Waiting for the second key…", test.Shell.Status);
        keymap.ReportChord(new ChordStep(ChordOutcome.Completed, "FormatCommand", "Ctrl+K, Ctrl+D"));
        Assert.Equal("Saved", test.Shell.Status);
        keymap.ReportChord(new ChordStep(ChordOutcome.Armed, Pending: "Ctrl+K"));
        keymap.ReportChord(new ChordStep(ChordOutcome.Cancelled, Pending: "Ctrl+K, Ctrl+Q"));
        Assert.Equal("Ctrl+K, Ctrl+Q is not a shortcut", test.Shell.Status);
    }

    [Fact]
    public async Task ChangesAreReadBackAndADamagedFileIsReported()
    {
        await File.WriteAllTextAsync(KeymapFile, """{ "shortcuts": { "SaveCommand": ["F6"] } }""");
        var (keymap, page) = await CreateAsync();
        Assert.Equal(["F6"], Row(page, "Save").Shortcuts.Select(chip => chip.Text));
        Assert.Equal("", page.Problem);

        await File.WriteAllTextAsync(KeymapFile, "{ not json");
        var (_, damaged) = await CreateAsync();
        Assert.Contains("could not be read", damaged.Problem);
        Assert.Equal(["Ctrl+S"], Row(damaged, "Save").Shortcuts.Select(chip => chip.Text));
        Assert.Null(keymap.LoadProblem);
    }
}
