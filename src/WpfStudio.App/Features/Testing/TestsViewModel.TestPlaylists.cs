using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>What playlists need from the shell beyond <see cref="ITestHost"/>.</summary>
public interface ITestPlaylistHost
{
    /// <summary>Asks for a playlist file; null when the person cancelled.</summary>
    Task<string?> PickPlaylistAsync(string? folder);
}

/// <summary>
/// Playlists: Visual Studio's <c>.playlist</c> files, each a set of tests by name. The pane lists those under the solution's folder and
/// those opened before, which the profile remembers per solution. While one is shown the list holds only its tests, and Run all, Run
/// affected, Run failed and the counts are about them alone. Tests are matched by their full name, the way Test Explorer writes them; a
/// playlist that names one case of a parameterized test stands for the whole test here.
/// </summary>
public sealed partial class TestsViewModel
{
    private const int MaximumNamesInNote = 10;
    private TestPlaylistStore? _playlistStore;
    private CancellationTokenSource? _playlistSearch;
    // The workspace the list of playlists was last filled for.
    private string? _playlistsFoundFor;
    // The playlist shown, as it was read, with the names of its tests as they are matched.
    private TestPlaylist? _playlist;
    private HashSet<string>? _playlistKeys;
    private readonly Dictionary<TestName, string> _playlistKeyOf = [];
    // Counts the readings of a playlist, so that a slow one that was chosen before another is dropped.
    private int _playlistReads;
    // The playlist whose note was closed; it is not shown again until another playlist is chosen.
    private string? _playlistNoteClosed;

    /// <summary>"All tests", the playlists found and remembered, and "Open a playlist file…".</summary>
    public ObservableCollection<TestPlaylistChoice> PlaylistChoices { get; } = [TestPlaylistChoice.All, TestPlaylistChoice.Open];
    /// <summary>The tree's Add to playlist menu: each playlist, then New playlist….</summary>
    public BulkObservableCollection<TestPlaylistMenuEntry> PlaylistMenu => field ??= [NewPlaylistEntry];
    private TestPlaylistMenuEntry NewPlaylistEntry => new("New playlist…", NewPlaylistCommand, null);

    [ObservableProperty]
    public partial TestPlaylistChoice? SelectedPlaylist { get; set; } = TestPlaylistChoice.All;

    partial void OnSelectedPlaylistChanged(TestPlaylistChoice? oldValue, TestPlaylistChoice? newValue)
    {
        if (newValue?.Kind == TestPlaylistChoiceKind.Open)
        {
            // The list goes back to what it showed while a file is picked, once it has let go of this choice.
            _dispatcher.Post(() =>
            {
                SelectedPlaylist = oldValue is { Kind: not TestPlaylistChoiceKind.Open } ? oldValue : TestPlaylistChoice.All;
                PickPlaylistAsync().Forget(fault => _host.ReportStatus(fault.Message));
            });
            return;
        }
        ShowPlaylistAsync(newValue?.Path).Forget(fault => _host.ReportStatus(fault.Message));
    }

    /// <summary>The Playlist list is open, and the playlists are looked for again.</summary>
    [ObservableProperty]
    public partial bool IsPlaylistPickerOpen { get; set; }

    partial void OnIsPlaylistPickerOpenChanged(bool value)
    {
        if (value) LookForPlaylists();
    }

    partial void OnIsShownChanged(bool oldValue, bool newValue)
    {
        if (newValue && !string.Equals(_playlistsFoundFor, _host.WorkspacePath, StringComparison.OrdinalIgnoreCase)) LookForPlaylists();
    }

    /// <summary>True while a playlist narrows the list.</summary>
    public bool IsPlaylistShown => _playlist is not null;

    /// <summary>What the pane says about the playlist shown: the tests it names that the solution does not have, and what it says that is not read here.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlaylistNote))]
    [NotifyPropertyChangedFor(nameof(IsPlaylistPanelShown))]
    public partial string PlaylistNote { get; private set; } = "";

    public bool HasPlaylistNote => PlaylistNote.Length > 0;

    /// <summary>The tests the playlist shown names that the solution does not have. Empty while the language service, which knows them all, is not running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissingTests))]
    [NotifyCanExecuteChangedFor(nameof(RemoveMissingCommand))]
    public partial IReadOnlyList<TestPlaylistTest> MissingTests { get; private set; } = [];

    public bool HasMissingTests => MissingTests.Count > 0;

    /// <summary>The New playlist… form, while it is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaylistPanelShown))]
    public partial TestPlaylistFormViewModel? PlaylistForm { get; private set; }

    /// <summary>Something of the playlists or the repeated runs is shown over the tests, so that its panel is there. The note waits while the run setup is open.</summary>
    public bool IsPlaylistPanelShown => HasPlaylistNote && !IsRunSetupOpen || PlaylistForm is not null || RepeatReport is not null;

    private TestPlaylistStore PlaylistStore => _playlistStore ??= new(_host.DataDirectory);

    // ------------------------------------------------------------------ Finding them

    private void LookForPlaylists()
    {
        if (_host.WorkspacePath is not { } workspace) return;
        _playlistSearch?.Cancel();
        var search = _playlistSearch = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        FindPlaylistsAsync(workspace, search.Token).Forget(fault => _host.ReportStatus("The test playlists could not be listed: " + fault.Message));
    }

    private async Task FindPlaylistsAsync(string workspace, CancellationToken token)
    {
        var store = PlaylistStore;
        var folder = FolderOf(workspace);
        // The folder tree and the profile are read off the UI thread.
        var (found, remembered) = await Task.Run(async () => (TestPlaylistFile.Find(folder, token), await store.LoadAsync(workspace, token)), token);
        if (token.IsCancellationRequested || !string.Equals(_host.WorkspacePath, workspace, StringComparison.OrdinalIgnoreCase)) return;
        _playlistsFoundFor = workspace;
        ListPlaylists([.. found.Paths, .. remembered]);
        if (found.IsCut) _host.ReportStatus($"Only the first {TestPlaylistFile.MaximumFiles} playlists under the solution's folder are listed");
        // The file shown may have been changed by another program.
        if (_playlist is { } shown && SelectedPlaylist?.Path is { } path && SamePath(shown.Path, path)) await ShowPlaylistAsync(path, reread: true);
    }

    /// <summary>Lists these playlists between "All tests" and "Open a playlist file…", by name, and keeps the one chosen.</summary>
    private void ListPlaylists(IEnumerable<string> paths)
    {
        var folder = _host.WorkspacePath is { } workspace ? FolderOf(workspace) : "";
        var distinct = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (SelectedPlaylist?.Path is { } chosen && !distinct.Contains(chosen, StringComparer.OrdinalIgnoreCase)) distinct.Add(chosen);
        // Two playlists of one name are told apart by their folders.
        var twice = distinct.GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase).Where(named => named.Count() > 1).Select(named => named.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = PlaylistChoices.Where(choice => choice.Path is not null).ToDictionary(choice => choice.Path!, StringComparer.OrdinalIgnoreCase);
        var playlists = distinct.Select(path =>
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var label = twice.Contains(name) ? $"{name} ({Where(path, folder)})" : name;
            return known.TryGetValue(path, out var choice) && (choice.Label == label || ReferenceEquals(choice, SelectedPlaylist)) ? choice : new(TestPlaylistChoiceKind.Playlist, path, label, path);
        }).OrderBy(choice => choice.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(choice => choice.Path, StringComparer.OrdinalIgnoreCase).ToList();
        // One by one, so that the list keeps what it shows chosen.
        List<TestPlaylistChoice> wanted = [TestPlaylistChoice.All, .. playlists, TestPlaylistChoice.Open];
        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < PlaylistChoices.Count && ReferenceEquals(PlaylistChoices[i], wanted[i])) continue;
            int at = -1;
            for (int j = i + 1; j < PlaylistChoices.Count && at < 0; j++) if (ReferenceEquals(PlaylistChoices[j], wanted[i])) at = j;
            if (at >= 0) PlaylistChoices.Move(at, i); else PlaylistChoices.Insert(i, wanted[i]);
        }
        while (PlaylistChoices.Count > wanted.Count) PlaylistChoices.RemoveAt(PlaylistChoices.Count - 1);
        PlaylistMenu.ReplaceAll([.. playlists.Select(choice => new TestPlaylistMenuEntry(choice.Label, AddToPlaylistCommand, choice.Path)), NewPlaylistEntry]);
    }

    /// <summary>The folder playlists are looked for and saved in: the solution's, or the folder opened as the workspace.</summary>
    private static string FolderOf(string workspace) => Directory.Exists(workspace) ? workspace : Path.GetDirectoryName(workspace) ?? workspace;

    private static string Where(string path, string folder)
    {
        var directory = Path.GetDirectoryName(path) ?? "";
        if (folder.Length == 0 || !directory.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return directory;
        var relative = Path.GetRelativePath(folder, directory);
        return relative == "." ? "solution folder" : relative;
    }

    private static bool SamePath(string? a, string? b) => a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens a playlist file from anywhere, lists it, remembers it for the solution and shows it.</summary>
    private async Task PickPlaylistAsync()
    {
        if (_host is not ITestPlaylistHost host) return;
        var folder = _host.WorkspacePath is { } workspace ? FolderOf(workspace) : null;
        if (await host.PickPlaylistAsync(folder) is not { } picked) return;
        var path = Path.GetFullPath(picked);
        // Read first, so that a file that is no playlist is not listed.
        try
        {
            await Task.Run(() => TestPlaylistFile.ReadAsync(path, _host.Lifetime), _host.Lifetime);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _host.ReportStatus(Unreadable(path, exception));
            return;
        }
        await RememberPlaylistAsync(path);
        ListPlaylists([.. PlaylistChoices.Where(choice => choice.Path is not null).Select(choice => choice.Path!), path]);
        SelectedPlaylist = PlaylistChoices.FirstOrDefault(choice => SamePath(choice.Path, path)) ?? SelectedPlaylist;
    }

    /// <summary>Opens the Tests pane with its Playlist list dropped down.</summary>
    [RelayCommand]
    private void ChoosePlaylist()
    {
        _messenger.Send(new ShowToolMessage(Workbenches.Tests));
        if (_host.WorkspacePath is null)
        {
            _host.ReportStatus("Open a solution to choose one of its test playlists");
            return;
        }
        IsPlaylistPickerOpen = true;
    }

    private async Task RememberPlaylistAsync(string path)
    {
        if (_host.WorkspacePath is not { } workspace) return;
        var store = PlaylistStore;
        await Task.Run(() => store.RememberAsync(workspace, path, _host.Lifetime), _host.Lifetime);
    }

    private static string Unreadable(string path, Exception exception) =>
        exception is InvalidDataException ? exception.Message : $"{Path.GetFileName(path)} could not be read: {exception.Message}";

    // ------------------------------------------------------------------ Showing one

    /// <summary>Shows the playlist at <paramref name="path"/>, or every test when it is null.</summary>
    /// <param name="reread">Read it again even when it is the one shown, as after it was changed.</param>
    private async Task ShowPlaylistAsync(string? path, bool reread = false)
    {
        int reading = ++_playlistReads;
        if (path is null)
        {
            SetPlaylist(null);
            return;
        }
        if (!reread && _playlist is { } shown && SamePath(shown.Path, path)) return;
        TestPlaylist playlist;
        try
        {
            playlist = await Task.Run(() => TestPlaylistFile.ReadAsync(path, _host.Lifetime), _host.Lifetime);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (reading != _playlistReads) return;
            _host.ReportStatus(Unreadable(path, exception));
            SelectedPlaylist = TestPlaylistChoice.All;
            return;
        }
        // Another was chosen meanwhile.
        if (reading != _playlistReads || !SamePath(SelectedPlaylist?.Path, path)) return;
        SetPlaylist(playlist);
        if (!reread) RememberPlaylistAsync(path).Forget(fault => _host.ReportStatus("The playlist could not be remembered for this solution: " + fault.Message));
    }

    private void SetPlaylist(TestPlaylist? playlist)
    {
        if (_playlist is null && playlist is null) return;
        if (!SamePath(_playlist?.Path, playlist?.Path)) _playlistNoteClosed = null;
        _playlist = playlist;
        _playlistKeys = playlist?.Tests.Select(test => test.Key).ToHashSet(StringComparer.Ordinal);
        OnPropertyChanged(nameof(IsPlaylistShown));
        Publish();
    }

    /// <summary>Another workspace: its playlists are looked for when the pane is next seen.</summary>
    private void ForgetPlaylists()
    {
        _playlistSearch?.Cancel();
        _playlistSearch = null;
        _playlistsFoundFor = null;
        _playlistKeyOf.Clear();
        _playlistReads++;
        _playlist = null;
        _playlistKeys = null;
        _playlistNoteClosed = null;
        SelectedPlaylist = TestPlaylistChoice.All;
        for (int i = PlaylistChoices.Count - 1; i >= 0; i--)
        {
            if (PlaylistChoices[i].Kind == TestPlaylistChoiceKind.Playlist)
                PlaylistChoices.RemoveAt(i);
        }
        PlaylistMenu.ReplaceAll([NewPlaylistEntry]);
        PlaylistForm = null;
        RepeatReport = null;
        PlaylistNote = "";
        MissingTests = [];
        OnPropertyChanged(nameof(IsPlaylistShown));
        if (IsShown) LookForPlaylists();
    }

    /// <summary>The name a test is matched by: its full name as <see cref="TestPlaylistFile.KeyOf"/> makes it.</summary>
    private string PlaylistKeyOf(TestName test)
    {
        if (!_playlistKeyOf.TryGetValue(test, out var key)) _playlistKeyOf[test] = key = TestPlaylistFile.KeyOf(test.FullName);
        return key;
    }

    /// <summary>The test is in the playlist shown, or no playlist is shown.</summary>
    private bool InPlaylist(TestNode test) => _playlistKeys is null || _playlistKeys.Contains(PlaylistKeyOf(test.Test));
    private bool InPlaylist(string className, string method) => _playlistKeys is null || _playlistKeys.Contains(PlaylistKeyOf(new(className, method)));
    private bool ShowsByPlaylist(TestNode test) => InPlaylist(test);

    /// <summary>What the playlist's tests did, counted as the pane counts all of them.</summary>
    private TestCounts PlaylistCounts() => _all.SelectMany(project => project.Methods()).Where(InPlaylist).Aggregate(default(TestCounts), (sum, test) => sum + test.Counts);

    /// <summary>What the pane says while a playlist is shown, in place of <paramref name="status"/>; the note is brought up to date as well.</summary>
    private string PlaylistStatus(TestCounts counts, string status)
    {
        var playlist = _playlist!;
        NotePlaylist();
        if (counts.Total > 0) return $"{playlist.Name}: {counts}";
        if (playlist.Tests.Count == 0) return $"{playlist.Name} names no test yet. Add tests to it from the list's context menu.";
        if (!_workspace.IsConnected) return $"The language service is not running, so the tests of {playlist.Name} are not known. Choose All tests and run them once to list them.";
        return _all.Count == 0 ? status : $"None of the tests in {playlist.Name} is in this solution";
    }

    /// <summary>Lists the tests the playlist names that the solution does not have, and what it says that is not read here.</summary>
    private void NotePlaylist()
    {
        // While tests run the list is only partly there.
        if (IsRunning) return;
        var playlist = _playlist;
        if (playlist is null || SamePath(_playlistNoteClosed, playlist.Path))
        {
            PlaylistNote = "";
            MissingTests = [];
            return;
        }
        IReadOnlyList<TestPlaylistTest> missing = [];
        // Without the language service only the tests that ran are known, and the others are not missing.
        if (_workspace.IsConnected && _all.Count > 0)
        {
            var known = _all.SelectMany(project => project.Methods()).Select(test => PlaylistKeyOf(test.Test)).ToHashSet(StringComparer.Ordinal);
            missing = [.. playlist.Tests.Where(test => !known.Contains(test.Key)).DistinctBy(test => test.Key)];
        }
        var parts = new List<string>();
        if (missing.Count == 1) parts.Add($"{missing[0].Name} is in {playlist.Name} but not in this solution.");
        else if (missing.Count > 1)
            parts.Add($"{missing.Count:N0} tests in {playlist.Name} are not in this solution: {string.Join(", ", missing.Take(MaximumNamesInNote).Select(test => test.Name))}"
                + (missing.Count > MaximumNamesInNote ? $" and {missing.Count - MaximumNamesInNote:N0} more." : "."));
        if (playlist.NotUnderstood.Count > 0)
            parts.Add($"{playlist.Name} has what is not read here, so the list leaves out {string.Join("; ", playlist.NotUnderstood)}."
                + (playlist.IsEditable ? "" : " Change those rules in Visual Studio."));
        if (!MissingTests.SequenceEqual(missing)) MissingTests = missing;
        PlaylistNote = string.Join(Environment.NewLine, parts);
    }

    [RelayCommand]
    private void ClosePlaylistNote()
    {
        _playlistNoteClosed = _playlist?.Path;
        PlaylistNote = "";
        MissingTests = [];
    }

    // ------------------------------------------------------------------ Running them

    /// <summary>The playlist's tests that the list knows, or null when none is, and the person has been told why.</summary>
    private IReadOnlyList<TestKey>? PlaylistKeys()
    {
        if (_playlist is not { } playlist) return null;
        TestKey[] keys = [.. _all.SelectMany(project => project.Methods()).Where(InPlaylist).Select(KeyOf)];
        if (keys.Length > 0) return keys;
        _host.ReportStatus(playlist.Tests.Count == 0 ? $"{playlist.Name} names no test yet"
            : !_workspace.IsConnected ? $"The language service is not running, so the tests of {playlist.Name} are not known. Choose All tests and run them once to list them."
            : $"None of the tests in {playlist.Name} is in this solution");
        return null;
    }

    /// <summary>Run all, while a playlist is shown.</summary>
    private Task RunPlaylistAsync() => RunAsync(_ => Task.FromResult(PlaylistKeys()), debug: false, default);

    /// <summary>Run affected, while a playlist is shown: the affected tests that are in it. Saves after it are still to be tested by a run of all.</summary>
    private Task RunAffectedInPlaylistAsync() => RunAsync(async token =>
    {
        if (await ChooseAffectedAsync(quiet: false, token) is not { } affected || _playlist is not { } playlist) return null;
        TestKey[] keys = [.. affected.Where(key => key.ClassName is { } type && key.Method is { } method && InPlaylist(type, method))];
        _host.ReportStatus(keys.Length == 0 ? $"None of the {Plural(affected.Count, "affected test")} is in {playlist.Name}" : $"{AffectedSummary}; {Plural(keys.Length, "of them is", "of them are")} in {playlist.Name}");
        return keys.Length == 0 ? null : keys;
    }, debug: false, default);

    private static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count:N0} {many}";

    // ------------------------------------------------------------------ Changing them

    /// <summary>The tests a row stands for in a playlist: a case stands for its test, and a class, project or group for the tests it shows.</summary>
    private static IReadOnlyList<TestNode> PlaylistTestsOf(TestNode? row) => row switch
    {
        null => [],
        { Kind: TestNodeKind.Method } => [row],
        { Kind: TestNodeKind.Case, Parent: { } test } => [test],
        _ => [.. Shown(row).Distinct()],
    };

    /// <summary>Adds the selected tests to a playlist of the Add to playlist menu.</summary>
    [RelayCommand]
    private Task AddToPlaylistAsync(TestPlaylistMenuEntry? entry) => _host.GuardAsync(async () =>
    {
        if (entry?.Path is not { } path) return;
        var tests = PlaylistTestsOf(Selected);
        if (tests.Count == 0)
        {
            _host.ReportStatus("Select a test, a class or a project first");
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path);
        if (await EditPlaylistAsync(path, [.. tests.Select(test => test.Test.FullName).Distinct()], []) is not { } change) return;
        int added = change.After - change.Before;
        _host.ReportStatus((added == 0 ? tests.Count == 1 ? $"{name} has {tests[0].Name} already" : $"{name} has these tests already"
            : added == 1 ? $"1 test added to {name}" : $"{added:N0} tests added to {name}") + change.Note);
        await RememberPlaylistAsync(path);
    });

    /// <summary>Takes the selected tests out of the playlist shown, with all of their cases.</summary>
    [RelayCommand]
    private Task RemoveFromPlaylistAsync(TestNode? row) => _host.GuardAsync(async () =>
    {
        if (_playlist is not { } playlist) return;
        var tests = PlaylistTestsOf(row ?? Selected);
        if (tests.Count == 0)
        {
            _host.ReportStatus("Select a test, a class or a project of the playlist first");
            return;
        }
        if (await EditPlaylistAsync(playlist.Path, [], [.. tests.Select(test => PlaylistKeyOf(test.Test)).Distinct()]) is not { } change) return;
        int removed = change.Before - change.After;
        _host.ReportStatus((removed == 1 ? $"1 test taken out of {playlist.Name}" : $"{removed:N0} tests taken out of {playlist.Name}") + change.Note);
    });

    private bool CanRemoveMissing() => MissingTests.Count > 0;

    /// <summary>Takes the tests the solution no longer has out of the playlist shown, once the person agreed.</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveMissing))]
    private Task RemoveMissingAsync() => _host.GuardAsync(async () =>
    {
        if (_playlist is not { } playlist || MissingTests is not { Count: > 0 } missing) return;
        var which = missing.Count == 1 ? missing[0].Name : $"the {missing.Count:N0} tests that are not in this solution";
        if (!await _host.Dialogs.ConfirmAsync("Remove missing tests", $"Take {which} out of {playlist.Name}? The file {Path.GetFileName(playlist.Path)} is changed; tests that come back later have to be added again.")) return;
        if (await EditPlaylistAsync(playlist.Path, [], [.. missing.Select(test => test.Key)]) is not { } change) return;
        int removed = change.Before - change.After;
        _host.ReportStatus((removed == 1 ? $"1 missing test taken out of {playlist.Name}" : $"{removed:N0} missing tests taken out of {playlist.Name}") + change.Note);
    });

    /// <summary>How many tests the playlist named before and after a change, and what else the person needs to know.</summary>
    private sealed record PlaylistChange(int Before, int After, string Note);

    /// <summary>
    /// Adds <paramref name="add"/> to the playlist at <paramref name="path"/> and takes out the tests whose keys are in
    /// <paramref name="removeKeys"/>, and shows it again when it is the one shown. Null when it could not be changed; the status says why.
    /// </summary>
    private async Task<PlaylistChange?> EditPlaylistAsync(string path, IReadOnlyList<string> add, IReadOnlyCollection<string> removeKeys)
    {
        PlaylistChange change;
        try
        {
            change = await Task.Run(async () =>
            {
                var text = await File.ReadAllTextAsync(path, _host.Lifetime);
                var before = TestPlaylistFile.Parse(path, text);
                var edited = TestPlaylistFile.Edit(before, text, add, removeKeys);
                var after = TestPlaylistFile.Parse(path, edited);
                if (edited != text) await AtomicFile.WriteAsync(path, TestPlaylistFile.Encode(edited), _host.Lifetime);
                var note = before.IsVersion1 || edited == text ? "" : $". {before.Name} was a version 2.0 playlist and is saved as version 1.0 now, which Visual Studio reads as well";
                return new PlaylistChange(before.Tests.DistinctBy(test => test.Key).Count(), after.Tests.DistinctBy(test => test.Key).Count(), note);
            }, _host.Lifetime);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _host.ReportStatus(exception is InvalidOperationException or InvalidDataException ? exception.Message : $"{Path.GetFileName(path)} could not be changed: {exception.Message}");
            return null;
        }
        if (_playlist is { } shown && SamePath(shown.Path, path)) await ShowPlaylistAsync(path, reread: true);
        return change;
    }

    /// <summary>Opens the New playlist… form for the selected tests.</summary>
    [RelayCommand]
    private void NewPlaylist()
    {
        if (_host.WorkspacePath is not { } workspace || FolderOf(workspace) is not { Length: > 0 } folder)
        {
            _host.ReportStatus("Open a solution to keep test playlists for it");
            return;
        }
        _messenger.Send(new ShowToolMessage(Workbenches.Tests));
        var taken = PlaylistChoices.Where(choice => choice.Path is not null).Select(choice => Path.GetFileNameWithoutExtension(choice.Path!)).ToArray();
        RepeatReport = null;
        IsRunSetupOpen = false;
        PlaylistForm = new([.. PlaylistTestsOf(Selected).Select(test => test.Test.FullName).Distinct()], folder, taken, CreatePlaylistAsync, () => PlaylistForm = null);
    }

    /// <summary>Saves the form's playlist beside the solution and lists it.</summary>
    private async Task CreatePlaylistAsync(TestPlaylistFormViewModel form)
    {
        var name = form.Name.Trim();
        var path = Path.Combine(form.Folder, name + TestPlaylistFile.Extension);
        var text = TestPlaylistFile.Create(form.Tests);
        try
        {
            bool created = await Task.Run(async () =>
            {
                if (File.Exists(path)) return false;
                await AtomicFile.WriteAsync(path, TestPlaylistFile.Encode(text), _host.Lifetime);
                return true;
            }, _host.Lifetime);
            if (!created)
            {
                form.Fail($"There is a file named {name}{TestPlaylistFile.Extension} there already.");
                return;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            form.Fail($"{name}{TestPlaylistFile.Extension} could not be saved: {exception.Message}");
            return;
        }
        if (ReferenceEquals(PlaylistForm, form)) PlaylistForm = null;
        ListPlaylists([.. PlaylistChoices.Where(choice => choice.Path is not null).Select(choice => choice.Path!), path]);
        _host.ReportStatus($"{name}{TestPlaylistFile.Extension} saved beside the solution" + (form.Tests.Count switch { 0 => "", 1 => " with 1 test", var count => $" with {count:N0} tests" })
            + $". Choose {name} under Playlist to see only its tests");
        RememberPlaylistAsync(path).Forget(fault => _host.ReportStatus("The playlist could not be remembered for this solution: " + fault.Message));
    }
}
