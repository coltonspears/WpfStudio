using System.Text;
using WpfStudio.Core.History;

namespace WpfStudio.Core.Tests;

public sealed class LocalHistoryStoreTests
{
    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    private sealed record Setup(string Root, string Workspace, string Folder, ManualTime Time)
    {
        public LocalHistoryStore Store(LocalHistoryLimits? limits = null) => new(Root, Workspace, Time, limits);
        public string File(string relative) => Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static Setup Create()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", "history", Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(directory, "My App");
        Directory.CreateDirectory(folder);
        return new(Path.Combine(directory, "data", "history"), Path.Combine(folder, "App.sln"), folder, new(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero)));
    }

    private static int ObjectCount(LocalHistoryStore store) =>
        Directory.Exists(Path.Combine(store.Folder, "objects")) ? Directory.EnumerateFiles(Path.Combine(store.Folder, "objects"), "*", SearchOption.AllDirectories).Count() : 0;

    [Fact]
    public async Task AVersionIsKeptOutsideTheWorkspaceAndReadBack()
    {
        var setup = Create();
        var store = setup.Store();
        var path = setup.File("Views/MainWindow.xaml.cs");
        var entry = await store.AddAsync(path, "class A {}\n", LocalHistoryReason.Saved);

        Assert.NotNull(entry);
        Assert.Equal("Views/MainWindow.xaml.cs", entry.Path);
        Assert.Equal(LocalHistoryReason.Saved, entry.Reason);
        Assert.Equal(setup.Time.Now, entry.Time);
        Assert.Null(entry.Added);
        Assert.StartsWith(Path.GetFullPath(setup.Root), store.Folder, StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(setup.Folder, "*", SearchOption.AllDirectories), item => !item.EndsWith("App.sln", StringComparison.Ordinal) && item.Contains("objects", StringComparison.Ordinal));

        setup.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await store.AddAsync(path, "class A {}\nclass B {}\n", LocalHistoryReason.Saved);
        Assert.Equal(1, second!.Added);
        Assert.Equal(0, second.Removed);

        // A new store, as in the next session, reads the same index.
        var entries = await setup.Store().EntriesForAsync(path);
        Assert.Equal([second.Id, entry.Id], entries.Select(e => e.Id));
        Assert.Equal("class A {}\n", await store.ReadTextAsync(entries[1]));
        Assert.Equal("class A {}\nclass B {}\n", await store.ReadTextAsync(entries[0]));
    }

    [Fact]
    public async Task TheSameTextIsNotAddedTwiceAndIsStoredOnce()
    {
        var setup = Create();
        var store = setup.Store();
        Assert.NotNull(await store.AddAsync(setup.File("A.cs"), "same", LocalHistoryReason.Opened));
        Assert.Null(await store.AddAsync(setup.File("A.cs"), "same", LocalHistoryReason.Saved));
        Assert.NotNull(await store.AddAsync(setup.File("B.cs"), "same", LocalHistoryReason.Saved));

        Assert.Equal(2, (await store.ReadAsync()).Entries.Count);
        Assert.Equal(1, ObjectCount(store));
        // A deletion is news even when the text is not.
        Assert.NotNull(await store.AddAsync(setup.File("A.cs"), "same", LocalHistoryReason.Deleted));
        Assert.Null(await store.AddAsync(setup.File("A.cs"), "same", LocalHistoryReason.Deleted));
    }

    [Fact]
    public async Task SavesWithinTenSecondsOfTheFirstSaveOfABurstBecomeOneVersion()
    {
        var setup = Create();
        var store = setup.Store();
        var path = setup.File("A.cs");
        var opened = await store.AddAsync(path, "one\n", LocalHistoryReason.Opened);
        setup.Time.Advance(TimeSpan.FromMinutes(5));
        await store.AddAsync(path, "one\ntwo\n", LocalHistoryReason.Saved, coalesce: true);
        setup.Time.Advance(TimeSpan.FromSeconds(4));
        await store.AddAsync(path, "one\ntwo\nthree\n", LocalHistoryReason.Saved, coalesce: true);
        setup.Time.Advance(TimeSpan.FromSeconds(4));
        var last = await store.AddAsync(path, "one\ntwo\nthree\nfour\n", LocalHistoryReason.Saved, coalesce: true);

        var entries = await store.EntriesForAsync(path);
        Assert.Equal([last!.Id, opened!.Id], entries.Select(e => e.Id));
        // Counted against the version before the burst.
        Assert.Equal(3, last.Added);
        Assert.Equal("one\ntwo\nthree\nfour\n", await store.ReadTextAsync(entries[0]));

        // Only 4 s after the previous save, but 12 s after the first of the burst: a version of its own.
        setup.Time.Advance(TimeSpan.FromSeconds(4));
        var next = await store.AddAsync(path, "five\n", LocalHistoryReason.Saved, coalesce: true);
        Assert.Equal([next!.Id, last.Id, opened.Id], (await store.EntriesForAsync(path)).Select(e => e.Id));
        // Without coalescing every save stays.
        await store.AddAsync(path, "six\n", LocalHistoryReason.Saved);
        Assert.Equal(4, (await store.EntriesForAsync(path)).Count);

        // Pruning drops the lines of replaced saves and their texts.
        await store.PruneAsync();
        Assert.Equal(4, (await setup.Store().EntriesForAsync(path)).Count);
        Assert.Equal(4, ObjectCount(store));
    }

    [Fact]
    public async Task AnHourOfSavingEveryFiveSecondsKeepsAVersionEveryTenSeconds()
    {
        var setup = Create();
        var store = setup.Store();
        var path = setup.File("A.cs");
        await store.AddAsync(path, "v0", LocalHistoryReason.Opened);
        for (var i = 1; i <= 720; i++)
        {
            setup.Time.Advance(TimeSpan.FromSeconds(5));
            await store.AddAsync(path, "v" + i, LocalHistoryReason.Saved, coalesce: true);
        }

        var saves = (await store.EntriesForAsync(path)).Where(e => e.Reason == LocalHistoryReason.Saved).ToArray();
        Assert.Equal(360, saves.Length);
        // No stretch of the hour is lost: kept saves are never more than one window apart.
        Assert.All(saves.Zip(saves.Skip(1)), pair => Assert.True(pair.First.Time - pair.Second.Time <= LocalHistoryStore.CoalesceWindow));
        Assert.Equal("v720", await store.ReadTextAsync(saves[0]));
        Assert.Equal("v360", await store.ReadTextAsync(saves[180]));
    }

    [Theory]
    [InlineData(LocalHistoryReason.BeforeRestore)]
    [InlineData(LocalHistoryReason.BeforeRefactor)]
    [InlineData(LocalHistoryReason.BeforeDiscard)]
    [InlineData(LocalHistoryReason.BeforeExternalChange)]
    public async Task ASnapshotOfTheSavedTextSurvivesTheSaveThatFollows(LocalHistoryReason reason)
    {
        var setup = Create();
        var store = setup.Store();
        var path = setup.File("A.cs");
        await store.AddAsync(path, "old\n", LocalHistoryReason.Opened);
        setup.Time.Advance(TimeSpan.FromMinutes(5));
        var saved = await store.AddAsync(path, "newer work\n", LocalHistoryReason.Saved, coalesce: true);
        // Restored or refactored seconds later: the text it replaces is the text just saved.
        setup.Time.Advance(TimeSpan.FromSeconds(2));
        var snapshot = await store.AddAsync(path, "newer work\n", reason);
        Assert.NotNull(snapshot);
        // Autosave writes the result inside the window of the earlier save.
        setup.Time.Advance(TimeSpan.FromSeconds(2));
        await store.AddAsync(path, "old\n", LocalHistoryReason.Saved, coalesce: true);

        var entries = await setup.Store().EntriesForAsync(path);
        Assert.Equal([LocalHistoryReason.Saved, reason, LocalHistoryReason.Saved, LocalHistoryReason.Opened], entries.Select(e => e.Reason));
        Assert.Contains(saved!.Id, entries.Select(e => e.Id));
        Assert.Equal("newer work\n", await store.ReadTextAsync(entries[1]));
        // The two versions of one text share one stored copy.
        Assert.Equal(2, ObjectCount(store));
    }

    [Fact]
    public async Task PruningRemovesExpiredVersionsAndTheirTexts()
    {
        var setup = Create();
        var store = setup.Store(new() { RetentionDays = 7 });
        await store.AddAsync(setup.File("Old.cs"), "old", LocalHistoryReason.Saved);
        await store.AddLabelAsync("before the layout");
        setup.Time.Advance(TimeSpan.FromDays(6));
        await store.AddAsync(setup.File("New.cs"), "new", LocalHistoryReason.Saved);
        setup.Time.Advance(TimeSpan.FromDays(2));

        var result = await store.PruneAsync();

        Assert.Equal(1, result.EntriesRemoved);
        Assert.Equal(1, result.ObjectsRemoved);
        var snapshot = await setup.Store().ReadAsync();
        Assert.Equal(["New.cs"], snapshot.Entries.Select(e => e.Path));
        Assert.Empty(snapshot.Labels);
        Assert.Equal(1, ObjectCount(store));
    }

    [Fact]
    public async Task AShorterRetentionSaysWhatItWouldRemoveBeforeRemovingIt()
    {
        var setup = Create();
        var store = setup.Store();
        var kept = setup.File("Kept.cs");
        await File.WriteAllTextAsync(kept, "now");
        await store.AddAsync(kept, "twenty days ago", LocalHistoryReason.Saved);
        await store.AddAsync(setup.File("Gone.cs"), "the last text of a deleted file", LocalHistoryReason.Deleted);
        await store.AddAsync(setup.File("Old.cs"), "a file on disk with only old versions", LocalHistoryReason.Saved);
        await File.WriteAllTextAsync(setup.File("Old.cs"), "on disk");
        setup.Time.Advance(TimeSpan.FromDays(10));
        await store.AddAsync(setup.File("Recent.cs"), "ten days ago, deleted since", LocalHistoryReason.Saved);
        setup.Time.Advance(TimeSpan.FromDays(10));
        await store.AddAsync(kept, "now", LocalHistoryReason.Saved);

        var forecast = await store.ForecastPruneAsync(store.Limits with { RetentionDays = 7 });

        Assert.Equal(new LocalHistoryPruneForecast(4, 4, 2), forecast);
        Assert.Equal("Keeping history for 7 days removes 4 versions of 4 files now, including the only kept copies of 2 deleted files. This cannot be undone.",
            LocalHistoryText.ShorterRetentionQuestion(7, forecast));
        // Asking removes nothing; the current period removes nothing either.
        Assert.Equal(5, (await setup.Store().ReadAsync()).Entries.Count);
        Assert.Null(LocalHistoryText.ShorterRetentionQuestion(30, await store.ForecastPruneAsync(store.Limits)));
        Assert.Equal("Keeping history for 14 days removes 3 versions of 3 files now, including the only kept copy of 1 deleted file. This cannot be undone.",
            LocalHistoryText.ShorterRetentionQuestion(14, await store.ForecastPruneAsync(store.Limits with { RetentionDays = 14 })));

        await store.SetRetentionDaysAsync(7);
        Assert.Equal(4, (await store.PruneAsync()).EntriesRemoved);
        Assert.Equal(["Kept.cs"], (await store.ReadAsync()).Entries.Select(e => e.Path));
    }

    public static TheoryData<int, bool> Encodings => new() { { 65001, true }, { 65001, false }, { 1200, true }, { 1201, true }, { 12000, true }, { 1252, false } };

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task AVersionKeepsTheEncodingAndByteOrderMarkOfItsFile(int codePage, bool bom)
    {
        var setup = Create();
        var encoding = codePage switch
        {
            65001 => new UTF8Encoding(bom),
            1200 => new UnicodeEncoding(false, bom),
            1201 => new UnicodeEncoding(true, bom),
            12000 => new UTF32Encoding(false, bom),
            _ => CodePagesEncodingProvider.Instance.GetEncoding(codePage)!,
        };
        const string Text = "// Café, naïve\nclass A { }\n";
        var original = WpfStudio.Core.Text.TextEncoding.Encode(Text, encoding).Bytes;
        var path = setup.File("A.cs");
        await File.WriteAllBytesAsync(path, original);
        var recorder = new LocalHistoryRecorder(setup.Store(), _ => { });
        recorder.RecordFromDisk(path, LocalHistoryReason.Opened);
        await recorder.FlushAsync();
        await recorder.DisposeAsync();

        // Read by the next session, then written back as Restore file does.
        var entry = Assert.Single(await setup.Store().EntriesForAsync(path));
        var text = await setup.Store().ReadTextAsync(entry);
        Assert.Equal(Text, text);
        Assert.Equal(original, WpfStudio.Core.Text.TextEncoding.Encode(text!, entry.Encoding ?? new UTF8Encoding(false)).Bytes);
        Assert.Equal(codePage == 65001 && !bom, entry.Encoding is null);
    }

    [Fact]
    public async Task TheSameTextInAnotherEncodingIsANewVersion()
    {
        var setup = Create();
        var store = setup.Store();
        var path = setup.File("A.cs");
        Assert.NotNull(await store.AddAsync(path, "text", LocalHistoryReason.Opened));
        Assert.Null(await store.AddAsync(path, "text", LocalHistoryReason.Saved, encoding: new UTF8Encoding(false)));
        var marked = await store.AddAsync(path, "text", LocalHistoryReason.Saved, encoding: new UTF8Encoding(true));
        Assert.Equal(new UTF8Encoding(true).GetPreamble(), marked!.Encoding!.GetPreamble());
        Assert.Null(await store.AddAsync(path, "text", LocalHistoryReason.Saved, encoding: Encoding.UTF8));
    }

    [Fact]
    public async Task LinesFromANewerBuildSurviveAPruneByThisOne()
    {
        var setup = Create();
        var store = setup.Store(new() { RetentionDays = 7 });
        var old = await store.AddAsync(setup.File("Old.cs"), "old", LocalHistoryReason.Saved);
        var time = System.Text.Json.JsonSerializer.Serialize(setup.Time.Now);
        // A reason this build does not know, naming the same text; a kind it does not know; a version with a property it does not know.
        string[] newer =
        [
            $$"""{"Kind":"entry","Id":"f1","Path":"Old.cs","Time":{{time}},"Reason":"Renamed","Size":3,"Hash":"{{old!.Hash}}","From":"Older.cs"}""",
            """{"Kind":"note","Text":"from a newer build"}""",
        ];
        await File.AppendAllLinesAsync(Path.Combine(store.Folder, "index.jsonl"), newer);
        setup.Time.Advance(TimeSpan.FromDays(6));
        var kept = await store.AddAsync(setup.File("Kept.cs"), "kept", LocalHistoryReason.Saved);
        var known = $$"""{"Kind":"entry","Id":"k2","Path":"Kept.cs","Time":{{System.Text.Json.JsonSerializer.Serialize(setup.Time.Now)}},"Reason":"Saved","Size":4,"Future":{"a":1},"Hash":"{{kept!.Hash}}"}""";
        await File.AppendAllLinesAsync(Path.Combine(store.Folder, "index.jsonl"), [known]);
        setup.Time.Advance(TimeSpan.FromDays(2));

        var result = await store.PruneAsync();

        // Only the expired version this build knows goes; its text stays, as the newer line names it.
        Assert.Equal(1, result.EntriesRemoved);
        Assert.Equal(0, result.ObjectsRemoved);
        var index = await File.ReadAllLinesAsync(Path.Combine(store.Folder, "index.jsonl"));
        Assert.Equal([.. newer, known], index.Skip(1).Where(line => !line.Contains("\"Kind\":\"entry\",\"Id\":\"" + kept.Id, StringComparison.Ordinal)));
        Assert.Equal(["Kept.cs", "Kept.cs"], (await setup.Store().ReadAsync()).Entries.Select(e => e.Path));
        Assert.Equal(2, ObjectCount(store));
    }

    [Fact]
    public async Task PruningKeepsTheNewestVersionsOfAFile()
    {
        var setup = Create();
        var store = setup.Store(new() { MaxEntriesPerFile = 3 });
        for (var i = 0; i < 6; i++)
        {
            await store.AddAsync(setup.File("A.cs"), "v" + i, LocalHistoryReason.Saved);
            setup.Time.Advance(TimeSpan.FromMinutes(1));
        }
        await store.AddAsync(setup.File("B.cs"), "b", LocalHistoryReason.Saved);

        await store.PruneAsync();

        var entries = await store.EntriesForAsync(setup.File("A.cs"));
        Assert.Equal(["v5", "v4", "v3"], await Task.WhenAll(entries.Select(async e => (await store.ReadTextAsync(e))!)));
        Assert.Single(await store.EntriesForAsync(setup.File("B.cs")));
        Assert.Equal(4, ObjectCount(store));
    }

    [Fact]
    public async Task PruningRemovesTheOldestVersionsUntilTheWorkspaceFits()
    {
        var setup = Create();
        var random = new Random(7);
        string Noise()
        {
            var bytes = new byte[4000];
            random.NextBytes(bytes);
            return Convert.ToBase64String(bytes);
        }
        var store = setup.Store();
        for (var i = 0; i < 5; i++)
        {
            await store.AddAsync(setup.File($"F{i}.cs"), Noise(), LocalHistoryReason.Saved);
            setup.Time.Advance(TimeSpan.FromMinutes(1));
        }
        var oneObject = new FileInfo(Directory.EnumerateFiles(Path.Combine(store.Folder, "objects"), "*", SearchOption.AllDirectories).First()).Length;
        store.Limits = store.Limits with { MaxWorkspaceBytes = oneObject * 2 + oneObject / 2 };

        var result = await store.PruneAsync();

        Assert.True(result.BytesKept <= store.Limits.MaxWorkspaceBytes);
        Assert.Equal(["F4.cs", "F3.cs"], (await store.ReadAsync()).Entries.Select(e => e.Path));
        Assert.Equal(2, ObjectCount(store));
    }

    [Theory]
    [InlineData("Signing.pfx")]
    [InlineData("Key.snk")]
    [InlineData(".env")]
    [InlineData(".env.local")]
    [InlineData("Config/secrets.json")]
    [InlineData("App.csproj.user")]
    [InlineData("bin/Debug/App.xml")]
    [InlineData("src/obj/project.assets.json")]
    [InlineData(".git/config")]
    [InlineData(".vs/settings.json")]
    [InlineData("web/node_modules/x/index.js")]
    public async Task FilesThatOftenHoldSecretsOrBuildOutputAreNotKept(string relative)
    {
        var setup = Create();
        Assert.True(LocalHistoryRules.IsExcluded(relative));
        Assert.Null(await setup.Store().AddAsync(setup.File(relative), "secret", LocalHistoryReason.Saved));
    }

    [Fact]
    public async Task LargeAndBinaryFilesAreSkipped()
    {
        var setup = Create();
        var store = setup.Store(new() { MaxFileBytes = 1000 });
        Assert.Null(await store.AddAsync(setup.File("Big.cs"), new string('x', 1001), LocalHistoryReason.Saved));
        Assert.NotNull(await store.AddAsync(setup.File("Small.cs"), new string('x', 1000), LocalHistoryReason.Saved));
        Assert.Null(await store.AddAsync(setup.File("Data.cs"), "MZ\0\0\u0003", LocalHistoryReason.Saved));
        Assert.Equal(2_097_152, new LocalHistoryLimits().MaxFileBytes);
    }

    [Fact]
    public async Task PathsAreNormalisedAndMustLieInTheWorkspace()
    {
        var setup = Create();
        var store = setup.Store();
        Assert.Equal("Views/A.cs", store.RelativePath(Path.Combine(setup.Folder, "Views", "..", "Views", "A.cs")));
        Assert.Null(store.RelativePath(Path.Combine(setup.Folder, "..", "Other", "A.cs")));
        Assert.Null(store.RelativePath(setup.Folder));
        Assert.Null(store.RelativePath(Path.Combine(Path.GetTempPath(), "A.cs")));
        Assert.Null(await store.AddAsync(Path.Combine(setup.Folder, "..", "Outside.cs"), "x", LocalHistoryReason.Saved));
        Assert.Null(store.FullPath("../Outside.cs"));
        Assert.Equal(setup.File("Views/A.cs"), store.FullPath("Views/A.cs"));
        // The same file under another spelling is one history.
        await store.AddAsync(setup.File("Views/A.cs"), "1", LocalHistoryReason.Saved);
        await store.AddAsync(Path.Combine(setup.Folder, ".", "Views", "A.cs"), "2", LocalHistoryReason.Saved);
        Assert.Equal(2, (await store.EntriesForAsync(setup.File("Views/A.cs"))).Count);
    }

    [Fact]
    public async Task ALineCutShortByACrashIsIgnoredAndLaterVersionsStayReadable()
    {
        var setup = Create();
        var store = setup.Store();
        await store.AddAsync(setup.File("A.cs"), "first", LocalHistoryReason.Saved);
        await File.AppendAllTextAsync(Path.Combine(store.Folder, "index.jsonl"), "{\"Kind\":\"entry\",\"Id\":\"abc\",\"Pa");

        var reopened = setup.Store();
        Assert.Single((await reopened.ReadAsync()).Entries);
        await reopened.AddAsync(setup.File("A.cs"), "second", LocalHistoryReason.Saved);

        var entries = await setup.Store().EntriesForAsync(setup.File("A.cs"));
        Assert.Equal(["second", "first"], await Task.WhenAll(entries.Select(async e => (await reopened.ReadTextAsync(e))!)));
        // A damaged line in the middle is skipped as well.
        await File.AppendAllTextAsync(Path.Combine(store.Folder, "index.jsonl"), "not json\n");
        await reopened.AddAsync(setup.File("A.cs"), "third", LocalHistoryReason.Saved);
        Assert.Equal(3, (await setup.Store().EntriesForAsync(setup.File("A.cs"))).Count);
    }

    [Fact]
    public async Task AVersionWhoseTextIsMissingReadsAsNull()
    {
        var setup = Create();
        var store = setup.Store();
        var entry = await store.AddAsync(setup.File("A.cs"), "text", LocalHistoryReason.Saved);
        Directory.Delete(Path.Combine(store.Folder, "objects"), true);
        Assert.Null(await store.ReadTextAsync(entry!));
    }

    [Fact]
    public async Task TwoWindowsAppendingAtOnceKeepEveryVersion()
    {
        var setup = Create();
        var first = setup.Store();
        var second = setup.Store();
        var writes = Enumerable.Range(0, 40).Select(i => Task.Run(() => (i % 2 == 0 ? first : second).AddAsync(setup.File($"F{i % 4}.cs"), "text " + i, LocalHistoryReason.Saved)));
        await Task.WhenAll(writes).WaitAsync(TimeSpan.FromSeconds(60));

        var entries = (await setup.Store().ReadAsync()).Entries;
        Assert.Equal(40, entries.Count);
        Assert.Equal(40, entries.Select(e => e.Id).Distinct().Count());
        Assert.Equal(40, (await first.ReadAsync()).Entries.Count);
        Assert.Equal(40, (await second.ReadAsync()).Entries.Count);
    }

    [Fact]
    public async Task AnIndexReplacedByAnotherWindowIsReadAgainInFull()
    {
        var setup = Create();
        var first = setup.Store(new() { MaxEntriesPerFile = 1 });
        var second = setup.Store();
        for (var i = 0; i < 3; i++) await second.AddAsync(setup.File("A.cs"), "v" + i, LocalHistoryReason.Saved);
        Assert.Equal(3, (await second.ReadAsync()).Entries.Count);

        await first.PruneAsync();
        await first.AddAsync(setup.File("B.cs"), "b", LocalHistoryReason.Saved);
        await first.AddAsync(setup.File("C.cs"), "c", LocalHistoryReason.Saved);

        Assert.Equal(["C.cs", "B.cs", "A.cs"], (await second.ReadAsync()).Entries.Select(e => e.Path));
    }

    [Fact]
    public async Task ClearingRemovesEveryVersionButKeepsTheRetention()
    {
        var setup = Create();
        var store = setup.Store();
        await store.SetRetentionDaysAsync(14);
        await store.AddAsync(setup.File("A.cs"), "a", LocalHistoryReason.Saved);
        await store.AddLabelAsync("checkpoint");

        await store.ClearAsync();

        var reopened = setup.Store();
        await reopened.LoadSettingsAsync();
        Assert.Equal(14, reopened.Limits.RetentionDays);
        var snapshot = await reopened.ReadAsync();
        Assert.Empty(snapshot.Entries);
        Assert.Empty(snapshot.Labels);
        Assert.Equal(0, ObjectCount(store));
        Assert.NotNull(await reopened.AddAsync(setup.File("A.cs"), "a", LocalHistoryReason.Saved));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SetRetentionDaysAsync(5));
    }

    [Fact]
    public async Task LabelsAreListedNewestFirstAndFilterTheWorkspaceView()
    {
        var setup = Create();
        var store = setup.Store();
        await store.AddAsync(setup.File("A.cs"), "a", LocalHistoryReason.Saved);
        setup.Time.Advance(TimeSpan.FromMinutes(1));
        var label = await store.AddLabelAsync("  before the new layout ");
        setup.Time.Advance(TimeSpan.FromMinutes(1));
        await store.AddAsync(setup.File("Views/B.xaml"), "b", LocalHistoryReason.Saved);
        await store.AddAsync(setup.File("C.cs"), "c", LocalHistoryReason.Label, label: label.Name);

        var snapshot = await store.ReadAsync();
        Assert.Equal("before the new layout", Assert.Single(snapshot.Labels).Name);
        Assert.Equal(["C.cs", "Views/B.xaml"], snapshot.Entries.Where(e => LocalHistoryText.Matches(e, null, label.Time)).Select(e => e.Path));
        Assert.Equal(["Views/B.xaml"], snapshot.Entries.Where(e => LocalHistoryText.Matches(e, "views", null)).Select(e => e.Path));
        Assert.Equal(["C.cs"], snapshot.Entries.Where(e => LocalHistoryText.Matches(e, "NEW LAYOUT", null)).Select(e => e.Path));
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddLabelAsync("  "));
    }

    [Fact]
    public void VersionsAreDescribedInPlainWords()
    {
        var now = new DateTimeOffset(2026, 12, 17, 10, 45, 0, TimeSpan.Zero);
        Assert.Equal("10:42 · 3 min ago", LocalHistoryText.When(now.AddMinutes(-3), now, TimeZoneInfo.Utc));
        Assert.Equal("just now", LocalHistoryText.Ago(TimeSpan.FromSeconds(20)));
        Assert.Equal("2 h ago", LocalHistoryText.Ago(TimeSpan.FromMinutes(150)));
        Assert.Equal("1 day ago", LocalHistoryText.Ago(TimeSpan.FromHours(30)));
        Assert.Equal("Today", LocalHistoryText.Day(now.AddHours(-1), now, TimeZoneInfo.Utc));
        Assert.Equal("Yesterday", LocalHistoryText.Day(now.AddDays(-1), now, TimeZoneInfo.Utc));
        Assert.Equal("+3 −1", LocalHistoryText.Lines(3, 1));
        Assert.Equal("−2", LocalHistoryText.Lines(0, 2));
        Assert.Equal("", LocalHistoryText.Lines(null, null));
    }

    [Fact]
    public async Task TheRecorderWritesInTheBackgroundAndReportsAFailureOnce()
    {
        var setup = Create();
        var failures = new List<Exception>();
        var store = setup.Store();
        await using (var recorder = new LocalHistoryRecorder(store, failures.Add))
        {
            var path = setup.File("A.cs");
            await File.WriteAllTextAsync(path, "\uFEFFon disk", new UTF8Encoding(true));
            recorder.RecordFromDisk(path, LocalHistoryReason.Opened);
            recorder.Record(path, "edited", LocalHistoryReason.Saved, coalesce: true);
            recorder.Record(setup.File("bin/A.dll"), "ignored", LocalHistoryReason.Saved);
            await recorder.FlushAsync().WaitAsync(TimeSpan.FromSeconds(30));
            var entries = await store.EntriesForAsync(path);
            Assert.Equal(["edited", "on disk"], await Task.WhenAll(entries.Select(async e => (await store.ReadTextAsync(e))!)));

            // The history folder cannot be created: a file stands where it should be.
            Directory.CreateDirectory(Path.GetDirectoryName(setup.Root)!);
            Directory.Delete(store.Folder, true);
            Directory.CreateDirectory(setup.Root);
            await File.WriteAllTextAsync(store.Folder, "in the way");
            recorder.Record(path, "lost 1", LocalHistoryReason.Saved);
            recorder.Record(path, "lost 2", LocalHistoryReason.Saved);
            await recorder.FlushAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        Assert.Single(failures);
    }

    [Fact]
    public async Task AStopGivesUpAPruneSoTheVersionsQueuedBehindItAreWritten()
    {
        var setup = Create();
        var store = setup.Store(new() { RetentionDays = 7 });
        await store.AddAsync(setup.File("Old.cs"), "old", LocalHistoryReason.Saved);
        setup.Time.Advance(TimeSpan.FromDays(8));
        var recorder = new LocalHistoryRecorder(store, _ => { });
        Task stopped;
        // The prune waits for another window's lock; WpfStudio closes with discarded edits queued behind it.
        await using (new FileStream(Path.Combine(store.Folder, "index.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            recorder.PruneSoon();
            await Task.Delay(100);
            recorder.Record(setup.File("Draft.cs"), "discarded", LocalHistoryReason.BeforeDiscard);
            stopped = recorder.StopAsync(TimeSpan.FromSeconds(20));
            await Task.Delay(300);
        }
        await stopped.WaitAsync(TimeSpan.FromSeconds(30));
        await recorder.DisposeAsync();

        // The discarded edits are kept; the prune was given up and the next session's prune does it.
        Assert.Equal(["Draft.cs", "Old.cs"], (await setup.Store().ReadAsync()).Entries.Select(e => e.Path));
    }

    [Fact]
    public async Task WorkLeftInTheQueueWhenAStopTimesOutDoesNotWaitForever()
    {
        var setup = Create();
        var store = setup.Store();
        Directory.CreateDirectory(store.Folder);
        var recorder = new LocalHistoryRecorder(store, _ => { });
        Task flushed, behind;
        // Another window holds the index, so the version waits for it until the stop gives up and cancels the queue.
        await using (new FileStream(Path.Combine(store.Folder, "index.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            recorder.Record(setup.File("A.cs"), "text", LocalHistoryReason.Saved);
            flushed = recorder.FlushAsync();
            behind = recorder.RunAsync((_, _) => Task.FromResult(true));
            await recorder.StopAsync(TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(30));
        }

        await flushed.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behind.WaitAsync(TimeSpan.FromSeconds(30)));
        await recorder.DisposeAsync();
    }
}
