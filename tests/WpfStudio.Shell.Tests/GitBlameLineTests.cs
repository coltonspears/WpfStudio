using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Git;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Blame beside the lines of any file in Git, and the History tab's commit graph.</summary>
public sealed class GitBlameLineTests
{
    // Commits are dated by the test, and "now" is fixed: nothing depends on the machine's clock or time zone.
    private static readonly DateTimeOffset CommitTime = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = CommitTime.AddDays(3).AddMinutes(30);

    [Fact]
    public async Task NoteAndRunsDescribeCommittedAndUncommittedLinesOfAnyFile()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.CommitAsync("notes.txt", "first\nsecond\n", "Add notes");
        await fixture.CommitAsync("notes.txt", "first\nsecond, revised\n", "Revise the second line");
        await using var workspace = new WorkspaceClient();
        // Unsaved: a third line that no commit has.
        var state = new DocumentState(fixture.File("notes.txt"), "first\nsecond, revised\nthird\n");
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        Assert.False(model.IsCSharp);

        var blamed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.GitChanged += () =>
        {
            if (model.Blame.Count > 0 && model.BlameVersion == model.State.Version) blamed.TrySetResult();
        };
        model.AttachBlameLineView(); // An editor shows the note: blame runs for a text file, not only for C#.
        await model.RefreshGitAsync(fixture.Service);
        await blamed.Task.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal("WpfStudio test, 3 days ago · Add notes", GitBlameLineView.NoteFor(model, 1, 4, Now));
        Assert.Equal("WpfStudio test, 3 days ago · Revise the second line", GitBlameLineView.NoteFor(model, 2, 4, Now));
        Assert.Equal("Not committed yet", GitBlameLineView.NoteFor(model, 3, 4, Now));
        Assert.Null(GitBlameLineView.NoteFor(model, 0, 4, Now));

        var runs = GitBlameLineText.Runs(model.Blame);
        Assert.Equal([(1, 1, "Add notes"), (2, 2, "Revise the second line"), (3, 3, "")],
            runs.Select(run => (run.FirstLine, run.LastLine, run.Commit.IsUncommitted ? "" : run.Commit.Summary)));
        Assert.Equal([1, 0, 0], GitBlameLineText.AgeBuckets(model.Blame).Take(3).Select(age => age == 0 ? 0 : 1));
    }

    [Fact]
    public Task CardClosesWhenTheWindowIsDeactivatedOrFocusLeavesTheEditor()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    using var fixture = await Fixture.CreateAsync();
                    await fixture.CommitAsync("notes.txt", "first\nsecond\n", "Add notes");
                    await using var workspace = new WorkspaceClient();
                    var state = new DocumentState(fixture.File("notes.txt"), "first\nsecond\n");
                    using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(dispatcher), _ => { });
                    var editor = new EditorSurface { ViewModel = model };
                    var view = editor.TextArea.LeftMargins.OfType<GitBlameLineMargin>().Single().View;
                    var blamed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    model.GitChanged += () =>
                    {
                        if (model.Blame.Count > 0 && model.BlameVersion == model.State.Version) blamed.TrySetResult();
                    };
                    view.Bind(model); // As the margin does when the editor is loaded; there is no window here.
                    await model.RefreshGitAsync(fixture.Service);
                    await blamed.Task.WaitAsync(TimeSpan.FromSeconds(60));

                    view.OpenCard(1, onNote: true);
                    Assert.True(view.HasCard);
                    view.WindowDeactivated(null, EventArgs.Empty);
                    Assert.False(view.HasCard);

                    view.OpenCard(1, onNote: true);
                    Assert.True(view.HasCard);
                    view.FocusLeft(editor, new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, editor, null));
                    Assert.False(view.HasCard);
                    view.Bind(null);
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    [Fact]
    public async Task WhileBlameIsBehindTheTextChangedLinesAreNotCommittedAndOthersWait()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.CommitAsync("notes.txt", "first\nsecond\n", "Add notes");
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(fixture.File("notes.txt"), "first\nsecond\n");
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.GitChanged += () =>
        {
            if (model.LineChanges.Count > 0) changed.TrySetResult();
        };
        await model.RefreshGitAsync(fixture.Service);
        Assert.NotNull(model.GitBase);

        // No editor shows the file, so this edit leaves no blame behind, as a pause in typing would before blame catches up.
        state.Content = "first\nchanged\nthird\n";
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Empty(model.Blame);
        Assert.Null(GitBlameLineView.NoteFor(model, 1, 3, Now));
        Assert.Equal("Not committed yet", GitBlameLineView.NoteFor(model, 2, 3, Now));
        Assert.Equal("Not committed yet", GitBlameLineView.NoteFor(model, 3, 3, Now));
    }

    [Fact]
    public async Task TogglesReachOpenEditorsAndPersist()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("notes.txt", "first\n");
        await test.Shell.OpenDocumentAsync(path);
        var editor = Assert.Single(test.Shell.Documents);
        Assert.True(editor.ShowCurrentLineBlame);
        Assert.False(editor.ShowBlameForEveryLine);

        var toggles = test.Shell.BlameLines;
        await toggles.Loaded;
        test.Shell.ToggleBlameForEveryLineCommand.Execute(null);
        test.Shell.ToggleCurrentLineBlameCommand.Execute(null);
        Assert.True(editor.ShowBlameForEveryLine);
        Assert.False(editor.ShowCurrentLineBlame);
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">blame for every line";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Hide blame for every line" && entry.Category == "View");
        test.Shell.Palette.Query = ">current line's author";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Show the current line's author" && entry.Category == "View");

        var file = Path.Combine(test.Root, "state", GitBlameLineSettings.FileName);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (await GitBlameLineSettings.LoadAsync(file) != new GitBlameLineSettings { ShowEveryLine = true, ShowCurrentLine = false })
        {
            Assert.True(DateTime.UtcNow < deadline, "The toggles were not saved.");
            await Task.Delay(25);
        }

        var reloaded = new GitBlameLineToggles(file, CancellationToken.None);
        await reloaded.LoadAsync();
        Assert.True(reloaded.ShowEveryLine);
        Assert.False(reloaded.ShowCurrentLine);
    }

    [Fact]
    public async Task GraphFollowsTheBranchAndHidesForAFileHistory()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.CommitAsync("notes.txt", "first\n", "Add notes");
        await fixture.RunAsync("checkout", "-q", "-b", "side");
        await fixture.CommitAsync("side.txt", "side\n", "Side change");
        await fixture.RunAsync("checkout", "-q", "main");
        await fixture.CommitAsync("notes.txt", "first\nmain\n", "Main change");
        await fixture.MergeAsync("side", "Merge side");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        var history = model.CommitHistory;
        Assert.Equal(4, history.History.Count);
        Assert.True(history.ShowsGraph);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (history.Graph?.Count != 4)
        {
            Assert.True(DateTime.UtcNow < deadline, "The graph was not computed.");
            await Task.Delay(25);
        }
        var graph = history.Graph;
        var merge = graph.RowOf(history.History[0].Id);
        Assert.NotNull(merge);
        Assert.True(merge.IsMerge);
        Assert.Equal(2, graph.Width);

        history.ShowFileHistory("notes.txt");
        Assert.False(history.ShowsGraph);
        Assert.Null(history.Graph);
    }

    private sealed class Fixture : IDisposable
    {
        public string Container { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-BlameLineTests-" + Guid.NewGuid().ToString("N"));
        public string Root => Path.Combine(Container, "repository with spaces");
        public GitService Service { get; } = new();
        private int _commits;
        public string File(string name) => Path.GetFullPath(Path.Combine(Root, name));

        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            Directory.CreateDirectory(fixture.Root);
            await fixture.RunAsync("init", "-q", "--initial-branch=main");
            await fixture.RunAsync("config", "user.name", "WpfStudio test");
            await fixture.RunAsync("config", "user.email", "wpfstudio-test@example.invalid");
            await fixture.RunAsync("config", "commit.gpgsign", "false");
            await fixture.RunAsync("config", "core.autocrlf", "false");
            return fixture;
        }

        /// <summary>Commits one file, dated a minute after the fixture's previous commit.</summary>
        public async Task CommitAsync(string name, string content, string message)
        {
            await System.IO.File.WriteAllTextAsync(File(name), content);
            await RunAsync("add", "--", name);
            await RunAsync(Dated(), "commit", "-q", "-m", message);
        }

        public Task<string> MergeAsync(string branch, string message) => RunAsync(Dated(), "merge", "--no-ff", "-q", "-m", message, branch);

        private Dictionary<string, string> Dated()
        {
            var date = CommitTime.AddMinutes(_commits++).ToString("yyyy-MM-ddTHH:mm:ssK", System.Globalization.CultureInfo.InvariantCulture);
            return new() { ["GIT_AUTHOR_DATE"] = date, ["GIT_COMMITTER_DATE"] = date };
        }

        public Task<string> RunAsync(params string[] arguments) => RunAsync(new Dictionary<string, string>(), arguments);

        private async Task<string> RunAsync(Dictionary<string, string> environment, params string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            foreach (var (name, value) in environment) start.Environment[name] = value;
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {await error}");
            return await output;
        }

        public void Dispose()
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(Container, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(Container, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
