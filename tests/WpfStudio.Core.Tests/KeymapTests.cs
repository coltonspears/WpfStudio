using WpfStudio.Core.Keymap;

namespace WpfStudio.Core.Tests;

public sealed class KeymapTests
{
    private static Shortcut S(string text) => Shortcut.Parse(text, out var error) ?? throw new InvalidOperationException(error);

    private static ShortcutMap Map(params (string Id, string Shortcut)[] defaults) =>
        new(defaults.GroupBy(item => item.Id).Select(group => KeyValuePair.Create(group.Key, (IReadOnlyList<Shortcut>)[.. group.Select(item => S(item.Shortcut))])));

    [Theory]
    [InlineData("Ctrl+K, Ctrl+C", "Ctrl+K, Ctrl+C")]
    [InlineData("ctrl+k,ctrl+c", "Ctrl+K, Ctrl+C")]
    [InlineData("Alt+Shift+T", "Alt+Shift+T")]
    [InlineData("Shift+Alt+T", "Alt+Shift+T")]
    [InlineData("F12", "F12")]
    [InlineData("Control+OemComma", "Ctrl+,")]
    [InlineData("Ctrl+,", "Ctrl+,")]
    [InlineData("Ctrl+,, Ctrl+K", "Ctrl+,, Ctrl+K")]
    [InlineData("Ctrl+K, E", "Ctrl+K, E")]
    [InlineData("Shift+Alt+=", "Alt+Shift+=")]
    [InlineData("Ctrl+`", "Ctrl+`")]
    [InlineData("Alt+\\", "Alt+\\")]
    [InlineData("Ctrl+\\, E", "Ctrl+\\, E")]
    [InlineData("Ctrl+Shift+Backspace", "Ctrl+Shift+Backspace")]
    [InlineData("Alt+PgDn", "Alt+PgDn")]
    [InlineData("Alt+Return", "Alt+Enter")]
    [InlineData("Ctrl+Num +", "Ctrl+Num +")]
    [InlineData("Ctrl+1", "Ctrl+1")]
    [InlineData("Win+Ctrl+F", "Ctrl+Win+F")]
    public void ParsesAndWritesShortcutsAsVisualStudioDoes(string text, string expected)
    {
        var shortcut = S(text);
        Assert.Equal(expected, shortcut.ToString());
        Assert.Equal(shortcut, S(shortcut.ToString()));
    }

    [Fact]
    public void WpfKeyAliasesAreOneKey()
    {
        Assert.Equal(new KeyStroke("Return", KeyModifiers.Alt), new KeyStroke("Enter", KeyModifiers.Alt));
        Assert.Equal(new KeyStroke("Oem3", KeyModifiers.Control), new KeyStroke("OemTilde", KeyModifiers.Control));
        Assert.Equal(new KeyStroke("Oem5", KeyModifiers.Alt), S("Alt+\\").First);
        Assert.Equal(new KeyStroke("Next", KeyModifiers.Alt), S("Alt+PgDn").First);
        Assert.Equal("OemTilde", S("Ctrl+`").First.Key);
        Assert.Equal("D1", S("Ctrl+1").First.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+K, Ctrl+C, Ctrl+D")]
    [InlineData("Ctrl+Mouse wheel")]
    [InlineData("Hyper+K")]
    public void RejectsTextThatIsNotAShortcut(string text)
    {
        Assert.Null(Shortcut.Parse(text, out var error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData("K", true)]
    [InlineData("Shift+K", true)]
    [InlineData("Ctrl+LeftShift", true)]
    [InlineData("Shift+F5", false)]
    [InlineData("F12", false)]
    [InlineData("Ctrl+K, C", false)]
    [InlineData("F5, F6", true)]
    [InlineData("Alt+M", false)]
    public void AShortcutMayNotTypeACharacter(string text, bool hasProblem) => Assert.Equal(hasProblem, S(text).Problem() is not null);

    [Fact]
    public void ChordStateArmsCompletesAndCancels()
    {
        var state = new KeyChordState();
        state.SetChords([KeyValuePair.Create(S("Ctrl+K, Ctrl+C"), "comment"), KeyValuePair.Create(S("Ctrl+K, Ctrl+U"), "uncomment"), KeyValuePair.Create(S("F12"), "ignored")]);
        var ctrlK = S("Ctrl+K").First;

        Assert.Equal(ChordOutcome.None, state.Press(S("Ctrl+C").First, 0).Outcome);
        Assert.Equal(ChordOutcome.None, state.Press(S("F12").First, 0).Outcome);
        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 10).Outcome);
        Assert.Equal(ctrlK, state.Armed);
        // Ctrl let go and pressed again between the keys does not end the wait.
        Assert.Equal(ChordOutcome.None, state.Press(new KeyStroke("LeftCtrl", KeyModifiers.Control), 20).Outcome);
        var done = state.Press(S("Ctrl+U").First, 30);
        Assert.Equal(ChordOutcome.Completed, done.Outcome);
        Assert.Equal("uncomment", done.CommandId);
        Assert.Equal("Ctrl+K, Ctrl+U", done.Pending);
        Assert.Null(state.Armed);

        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 40).Outcome);
        var cancelled = state.Press(S("Ctrl+Q").First, 50);
        Assert.Equal(ChordOutcome.Cancelled, cancelled.Outcome);
        Assert.Null(cancelled.CommandId);
        Assert.Null(state.Armed);
        // After a cancel the next key is an ordinary key again.
        Assert.Equal(ChordOutcome.None, state.Press(S("Ctrl+C").First, 60).Outcome);
    }

    [Fact]
    public void ChordStateForgetsAWaitAfterItsTimeoutAndStartsNoChordWhereItMayNot()
    {
        var state = new KeyChordState { Timeout = TimeSpan.FromSeconds(1) };
        state.SetChords([KeyValuePair.Create(S("Ctrl+K, Ctrl+K"), "bookmark")]);
        var ctrlK = S("Ctrl+K").First;
        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 0).Outcome);
        // Too late: this Ctrl+K starts a new wait instead of finishing the old one.
        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 5_000).Outcome);
        Assert.Equal("bookmark", state.Press(ctrlK, 5_500).CommandId);
        // A wait that ran out is reported once, and the key goes through.
        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 5_600).Outcome);
        Assert.Equal(ChordOutcome.TimedOut, state.Press(S("Ctrl+C").First, 9_000).Outcome);
        Assert.Null(state.Armed);

        Assert.Equal(ChordOutcome.None, state.Press(ctrlK, 6_000, mayStart: false).Outcome);
        Assert.Equal(ChordOutcome.None, state.Press(ctrlK, 6_000, isRepeat: true).Outcome);
        Assert.Null(state.Armed);
        Assert.Equal(ChordOutcome.Armed, state.Press(ctrlK, 7_000).Outcome);
        state.Reset();
        Assert.Null(state.Armed);
    }

    [Fact]
    public void MapAppliesChangesAndResets()
    {
        var map = Map(("FormatCommand", "Ctrl+Shift+F"), ("FormatCommand", "Ctrl+K, Ctrl+D"), ("SaveCommand", "Ctrl+S"));
        Assert.Equal(["FormatCommand", "SaveCommand"], map.Commands);
        Assert.Equal([S("Ctrl+Shift+F"), S("Ctrl+K, Ctrl+D")], map.Current("FormatCommand"));
        Assert.False(map.HasChanges);

        map.Add("FormatCommand", S("Ctrl+Alt+F"));
        Assert.True(map.IsChanged("FormatCommand"));
        Assert.Equal("FormatCommand", map.CommandFor(S("Ctrl+Alt+F")));
        map.Remove("FormatCommand", S("Ctrl+Alt+F"));
        // Back to the defaults is no change at all.
        Assert.False(map.IsChanged("FormatCommand"));

        map.Remove("SaveCommand", S("Ctrl+S"));
        Assert.True(map.IsChanged("SaveCommand"));
        Assert.Empty(map.Current("SaveCommand"));
        Assert.Null(map.CommandFor(S("Ctrl+S")));
        map.Reset("SaveCommand");
        Assert.Equal([S("Ctrl+S")], map.Current("SaveCommand"));

        map.Set("SaveCommand", [S("F6")]);
        map.Set("FormatCommand", []);
        map.ResetAll();
        Assert.False(map.HasChanges);
        Assert.Equal("SaveCommand", map.CommandFor(S("Ctrl+S")));
    }

    [Fact]
    public void ConflictsNameTheOtherCommandAndReassignTakesTheShortcut()
    {
        var map = Map(("SaveCommand", "Ctrl+S"), ("CommentSelection", "Ctrl+K, Ctrl+C"), ("BookmarkCommand", "Ctrl+K, Ctrl+K"), ("FormatCommand", "Ctrl+Shift+F"));

        var same = Assert.Single(map.ConflictsWith("FormatCommand", S("Ctrl+S")));
        Assert.Equal(new ShortcutConflict("SaveCommand", S("Ctrl+S")), same);
        Assert.Empty(map.ConflictsWith("SaveCommand", S("Ctrl+S")));
        // A one-key shortcut that is the first key of chords conflicts with each of them, and the other way round.
        Assert.Equal(["CommentSelection", "BookmarkCommand"], map.ConflictsWith("FormatCommand", S("Ctrl+K")).Select(conflict => conflict.CommandId));
        Assert.Empty(map.ConflictsWith("FormatCommand", S("Ctrl+K, Ctrl+D")));
        Assert.Equal("SaveCommand", Assert.Single(map.ConflictsWith("FormatCommand", S("Ctrl+S, Ctrl+D"))).CommandId);

        map.Reassign("FormatCommand", S("Ctrl+K"));
        Assert.Empty(map.Current("CommentSelection"));
        Assert.Empty(map.Current("BookmarkCommand"));
        Assert.Equal([S("Ctrl+Shift+F"), S("Ctrl+K")], map.Current("FormatCommand"));
        Assert.Empty(map.Conflicts("FormatCommand"));

        map.Add("SaveCommand", S("Ctrl+Shift+F"));
        Assert.Equal("FormatCommand", Assert.Single(map.Conflicts("SaveCommand")).CommandId);
    }

    [Fact]
    public void ReassignTakesACollidingShortcutFromTheCommandItselfToo()
    {
        var map = Map(("CommentSelection", "Ctrl+K, Ctrl+C"), ("BookmarkCommand", "Ctrl+K, Ctrl+K"), ("SaveCommand", "Ctrl+S"));

        // The command's own chord is named too: it would swallow Ctrl+K and the new one-key shortcut would never run.
        Assert.Equal([new ShortcutConflict("CommentSelection", S("Ctrl+K, Ctrl+C")), new ShortcutConflict("BookmarkCommand", S("Ctrl+K, Ctrl+K"))], map.ConflictsWith("CommentSelection", S("Ctrl+K")));
        map.Reassign("CommentSelection", S("Ctrl+K"));
        Assert.Equal([S("Ctrl+K")], map.Current("CommentSelection"));
        Assert.Empty(map.Current("BookmarkCommand"));
        Assert.Empty(map.Conflicts("CommentSelection"));

        // The other way round: a chord whose first key is the command's own one-key shortcut.
        Assert.Equal([new ShortcutConflict("SaveCommand", S("Ctrl+S"))], map.ConflictsWith("SaveCommand", S("Ctrl+S, Ctrl+D")));
        map.Reassign("SaveCommand", S("Ctrl+S, Ctrl+D"));
        Assert.Equal([S("Ctrl+S, Ctrl+D")], map.Current("SaveCommand"));

        // The same shortcut again is no conflict, and a command whose shortcuts collide with each other reports it.
        Assert.Empty(map.ConflictsWith("SaveCommand", S("Ctrl+S, Ctrl+D")));
        map.Set("SaveCommand", [S("Ctrl+S"), S("Ctrl+S, Ctrl+D")]);
        Assert.Equal([new ShortcutConflict("SaveCommand", S("Ctrl+S, Ctrl+D")), new ShortcutConflict("SaveCommand", S("Ctrl+S"))], map.Conflicts("SaveCommand"));
        map.Reset("SaveCommand");
        Assert.Empty(map.Conflicts("SaveCommand"));
    }

    [Fact]
    public void ChangesForCommandsThisBuildLacksAreKeptButNotUsed()
    {
        var map = new ShortcutMap([KeyValuePair.Create("SaveCommand", (IReadOnlyList<Shortcut>)[S("Ctrl+S")])],
            new Dictionary<string, IReadOnlyList<Shortcut>> { ["GoneCommand"] = [S("Ctrl+S")], ["SaveCommand"] = [S("F2")] });
        Assert.Equal([S("F2")], map.Current("SaveCommand"));
        Assert.Empty(map.Current("GoneCommand"));
        Assert.DoesNotContain("GoneCommand", map.Commands);
        Assert.Empty(map.ConflictsWith("SaveCommand", S("Ctrl+S")));
        Assert.True(map.Overrides.ContainsKey("GoneCommand"));
    }

    [Fact]
    public void CatalogNamesCommandsAndSplitsIds()
    {
        Assert.Equal(new KeymapCommand("FormatCommand", "Format document", "Code"), ShortcutCatalog.Describe("FormatCommand"));
        Assert.Equal("Step over", ShortcutCatalog.Describe("Debugger.StepOverCommand").Name);
        var unknown = ShortcutCatalog.Describe("Debugger.StepBackCommand");
        Assert.Equal(("Step back", "Debugger"), (unknown.Name, unknown.Category));
        Assert.Equal("Show tool (Output)", ShortcutCatalog.Describe("ShowToolCommand:Output").Name);
        Assert.Equal(("ShowToolCommand", "Terminal"), ShortcutCatalog.Split("ShowToolCommand:Terminal"));
        Assert.Equal(("SaveCommand", (string?)null), ShortcutCatalog.Split("SaveCommand"));
        Assert.Equal("ShowToolCommand:Terminal", ShortcutCatalog.CommandId("ShowToolCommand", "Terminal"));
        Assert.True(ShortcutCatalog.IsEditorCommand(ShortcutCatalog.CommentSelection));
        Assert.All(ShortcutCatalog.VisualStudioChords, chord => Assert.Null(S(chord.Shortcut).Problem()));
        Assert.All(ShortcutCatalog.VisualStudioChords, chord => Assert.True(S(chord.Shortcut).IsChord));
        // Each Visual Studio chord is named by the catalog, not by the fallback.
        Assert.All(ShortcutCatalog.VisualStudioChords, chord => Assert.NotEqual("Other", ShortcutCatalog.Describe(chord.Id).Category));
    }

    private static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task StoreRoundTripsChangesAndStartsEmpty()
    {
        var directory = NewDirectory();
        var store = new KeymapStore(directory);
        var empty = await store.LoadAsync();
        Assert.Empty(empty.Overrides);
        Assert.Null(empty.Problem);

        await store.SaveAsync(new Dictionary<string, IReadOnlyList<Shortcut>> { ["FormatCommand"] = [S("Ctrl+K, Ctrl+D"), S("Ctrl+,")], ["SaveCommand"] = [] });
        var loaded = await new KeymapStore(directory).LoadAsync();
        Assert.Null(loaded.Problem);
        Assert.Equal([S("Ctrl+K, Ctrl+D"), S("Ctrl+,")], loaded.Overrides["FormatCommand"]);
        Assert.Empty(loaded.Overrides["SaveCommand"]);
        Assert.Contains("\"Ctrl+K, Ctrl+D\"", await File.ReadAllTextAsync(Path.Combine(directory, KeymapStore.FileName)));
    }

    [Fact]
    public async Task ADamagedFileFallsBackToTheDefaultsSaysSoAndIsKeptBeforeTheNextSave()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, KeymapStore.FileName);
        await File.WriteAllTextAsync(path, "{ \"shortcuts\": { \"SaveCommand\": [\"Ctrl+S\" ");
        var store = new KeymapStore(directory);
        var loaded = await store.LoadAsync();
        Assert.Empty(loaded.Overrides);
        Assert.Contains("could not be read", loaded.Problem);

        await store.SaveAsync(new Dictionary<string, IReadOnlyList<Shortcut>> { ["SaveCommand"] = [S("F6")] });
        Assert.StartsWith("{ \"shortcuts\"", await File.ReadAllTextAsync(path + ".bak"));
        Assert.Equal([S("F6")], (await new KeymapStore(directory).LoadAsync()).Overrides["SaveCommand"]);
    }

    [Fact]
    public async Task ShortcutsThatCannotBeReadAreLeftOutAndNamed()
    {
        var directory = NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(directory, KeymapStore.FileName), """{ "version": 1, "shortcuts": { "SaveCommand": ["Ctrl+S", "Banana+Q", "K"] } }""");
        var loaded = await new KeymapStore(directory).LoadAsync();
        Assert.Equal([S("Ctrl+S")], loaded.Overrides["SaveCommand"]);
        Assert.Contains("\"Banana+Q\" for SaveCommand", loaded.Problem);
        Assert.Contains("\"K\" for SaveCommand", loaded.Problem);
    }
}
