using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Debugging.DebugInline;
using WpfStudio.Core.Documents;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Inline values while debugging, driven through the debugger view model as the shell sees it: the program's values come from a
/// reader the test supplies, so no debugger runs.
/// </summary>
public sealed class DebugInlineShellTests
{
    private const string Sample = "class Sample\n{\n    void Run(int count)\n    {\n        var total = count * 2;\n        total++;\n        Use(total);\n    }\n}\n";
    private const string Other = "class Other\n{\n    void Go(int limit)\n    {\n        var left = limit;\n    }\n}\n";

    private static DapVariable Var(string name, string value) => new(name, value, "int", 0);

    private static async Task<(EditorViewModel Document, string Path)> OpenAsync(ShellTestContext test, string name, string text)
    {
        var path = Path.GetFullPath(await test.CreateFileAsync(name, text));
        await test.Shell.OpenDocumentAsync(path);
        return (test.Shell.Documents.Single(document => string.Equals(document.State.Path, path, StringComparison.OrdinalIgnoreCase)), path);
    }

    /// <summary>Waits for the document's notes to be something other than <paramref name="other"/>, with a deadline.</summary>
    private static async Task<DebugInlineNotes> NotesAsync(EditorViewModel document, DebugInlineNotes? other = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (document.DebugInlineNotes is null || ReferenceEquals(document.DebugInlineNotes, other))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("No inline values were shown.");
            await Task.Delay(20);
        }
        return document.DebugInlineNotes;
    }

    [Fact]
    public Task AStopIsShownWhereEditsHaveMovedItsLine() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Edited.cs", Sample);
        shell.DebugInlineReader = (_, _) => Task.FromResult<DebugInlineFrameValues?>(new(1, [Var("count", "3"), Var("total", "6")], []));
        await shell.InlineDebugValues.Loaded;

        // The program runs, built from the text as it was before this edit.
        using (shell.Debugger.BeginProgram())
        {
            document.State.Content = "// one\n// two\n" + Sample;
            shell.Debugger.IsStopped = true;
            shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 6);
            Assert.Equal("total = 6", (await NotesAsync(document)).At(8)!.Text);
            Assert.Equal(8, document.ExecutionLine);

            // It stays with the statement while typing goes on.
            document.State.Content = "// zero\n" + document.State.Content;
            Assert.Equal(9, document.ExecutionLine);
        }
        shell.Debugger.IsStopped = false;
    });

    [Fact]
    public Task ValuesAppearWhenTheDebuggerStopsAndGoWhenItContinues() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        int reads = 0;
        shell.DebugInlineReader = (_, _) => { reads++; return Task.FromResult<DebugInlineFrameValues?>(new(1, [Var("count", "3"), Var("total", "6")], [])); };
        await shell.InlineDebugValues.Loaded;
        Assert.True(shell.InlineDebugValues.ShowValues);

        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 6);
        var notes = await NotesAsync(document);
        Assert.Equal("count = 3", notes.At(3)!.Text);
        Assert.Equal("total = 6, count = 3", notes.At(5)!.Text);
        Assert.Equal("total = 6", notes.At(6)!.Text);
        Assert.Null(notes.At(7)); // Below the stopped line.
        Assert.Equal(1, reads);

        shell.Debugger.IsStopped = false;
        Assert.Null(document.DebugInlineNotes);

        // The next stop, before its frames are listed: the frame from the last one is still selected, and is not read again.
        shell.Debugger.IsStopped = true;
        Assert.Equal(1, reads);
        Assert.Null(document.DebugInlineNotes);
    });

    [Fact]
    public Task APinnedExpressionShowsItsValueOnItsLineAtEveryStopInThatMember() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string text = "class Sample\n{\n    void Run(int count)\n    {\n        var total = count * 2;\n        total++;\n        Use(total);\n    }\n\n    void Use(int total)\n    {\n        total--;\n    }\n}\n";
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", text);
        await shell.InlineDebugValues.Loaded;
        int stop = 1;
        shell.DebugInlineReader = (_, _) => Task.FromResult<DebugInlineFrameValues?>(new(stop, [Var("count", "3"), Var("total", "6")], []));
        shell.PinnedReader = (_, expressions, _) => Task.FromResult<IReadOnlyDictionary<string, string>?>(
            expressions.Where(expression => expression != "gone").ToDictionary(expression => expression, _ => (stop * 10).ToString(System.Globalization.CultureInfo.InvariantCulture)));

        // Pinned from the caret before anything runs: an expression below where the program will stop, and one it will not know.
        document.State.CaretOffset = text.IndexOf("total);", StringComparison.Ordinal) + 1;
        document.State.CaretLine = 7;
        await shell.Breakpoints.PinValueCommand.ExecuteAsync(null);
        Assert.StartsWith("total stays on line 7", shell.Status, StringComparison.Ordinal);
        await shell.Debugger.TogglePinAsync(path, 6, "gone");
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 5);
        var first = await NotesAsync(document);
        Assert.Equal("total = 10", first.At(7)!.Text);
        Assert.True(Assert.Single(first.At(7)!.Values).Pinned);
        Assert.Null(first.At(6));

        // It takes the place of the variable's own value on its line, before the others there.
        await shell.Debugger.TogglePinAsync(path, 5, "count");
        var second = await NotesAsync(document, first);
        Assert.Equal("count = 10, total = 6", second.At(5)!.Text);

        // Only the pinned ones are left without the others, and go up with their lines.
        shell.InlineDebugValues.ShowValues = false;
        var third = await NotesAsync(document, second);
        Assert.Equal("count = 10", third.At(5)!.Text);
        Assert.Null(third.At(3));
        document.State.Content = "// Added.\n" + text;
        var moved = await NotesAsync(document, third);
        Assert.Equal("total = 10", moved.At(8)!.Text);
        document.State.Content = text;

        // A later stop marks what changed, and one in another member, where the name means something else, shows nothing.
        shell.Debugger.IsStopped = false;
        Assert.Null(document.DebugInlineNotes);
        stop = 2;
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(2, "Sample.Run", path, 6);
        var later = await NotesAsync(document);
        Assert.Equal(("20", true), (later.At(7)!.Values[0].Value, later.At(7)!.Values[0].Changed));
        shell.Debugger.SelectedFrame = new DebugFrame(3, "Sample.Use", path, 12);
        Assert.Equal(0, (await NotesAsync(document, later)).Count);

        shell.Debugger.ClearPinnedCommand.Execute(null);
        Assert.Null(document.DebugInlineNotes);
        Assert.False(shell.Debugger.ClearPinnedCommand.CanExecute(null));
    });

    [Fact]
    public Task ValuesFollowTheFrameChosenInTheCallStack() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (sample, samplePath) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        var (other, otherPath) = await OpenAsync(test, "Inline/Other.cs", Other);
        shell.DebugInlineReader = (frame, _) => Task.FromResult<DebugInlineFrameValues?>(frame.Name == "Other.Go"
            ? new(1, [Var("limit", "9"), Var("left", "9")], [])
            : new(1, [Var("count", "3"), Var("total", "6")], []));
        _ = shell.InlineDebugValues;
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Other.Go", otherPath, 5);
        Assert.Equal("left = 9, limit = 9", (await NotesAsync(other)).At(5)!.Text);
        Assert.Null(sample.DebugInlineNotes);

        // The caller's frame, in another file: the values move there.
        shell.Debugger.SelectedFrame = new DebugFrame(2, "Sample.Run", samplePath, 7);
        Assert.Null(other.DebugInlineNotes);
        Assert.Equal("total = 6", (await NotesAsync(sample)).At(7)!.Text);

        // A frame without source shows nothing anywhere.
        shell.Debugger.SelectedFrame = new DebugFrame(3, "External", null, 0);
        Assert.Null(sample.DebugInlineNotes);
        Assert.Null(other.DebugInlineNotes);
    });

    [Fact]
    public Task TurnedOffNothingIsReadOrShownAndTheChoiceIsKept() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        // Saved off in an earlier session.
        var settings = Path.Combine(test.Root, "state", DebugInlineSettings.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        await new DebugInlineSettings { ShowValues = false }.SaveAsync(settings);
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        int reads = 0;
        shell.DebugInlineReader = (_, _) => { reads++; return Task.FromResult<DebugInlineFrameValues?>(new(1, [Var("total", "6")], [])); };
        await shell.InlineDebugValues.Loaded;
        Assert.False(shell.InlineDebugValues.ShowValues);

        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 6);
        Assert.Equal(0, reads); // The read starts at once when values are on; off, it never starts.
        Assert.Null(document.DebugInlineNotes);

        shell.CommandPaletteCommand.Execute(null);
        shell.Palette.Query = ">inline values while debugging";
        Assert.Contains(shell.Palette.Results, entry => entry.Label == "Show inline values while debugging" && entry.Category == "Debug");
        shell.ToggleInlineDebugValuesCommand.Execute(null);
        Assert.True(shell.InlineDebugValues.ShowValues);
        Assert.Equal("total = 6", (await NotesAsync(document)).At(6)!.Text);
        Assert.Equal(1, reads);

        shell.ToggleInlineDebugValuesCommand.Execute(null);
        Assert.Null(document.DebugInlineNotes);
    });

    [Fact]
    public Task AValueThatChangedSinceThePreviousStopIsMarked() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        int stop = 1;
        shell.DebugInlineReader = (_, _) => Task.FromResult<DebugInlineFrameValues?>(new(stop, [Var("count", "3"), Var("total", stop == 1 ? "6" : "7")], []));
        _ = shell.InlineDebugValues;
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 6);
        var first = await NotesAsync(document);
        Assert.DoesNotContain(first.Lines.Values.SelectMany(note => note.Values), value => value.Changed);

        // A step: the debugger gives the stop new frames, and the values are read again.
        stop = 2;
        shell.Debugger.SelectedFrame = null;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 7);
        var second = await NotesAsync(document, first);
        Assert.Equal([("total", true)], second.At(7)!.Values.Select(value => (value.Label, value.Changed)));
        Assert.Equal([("total", true), ("count", false)], second.At(5)!.Values.Select(value => (value.Label, value.Changed)));
    });

    [Fact]
    public Task AValueChangedWhileStoppedIsReadAgainAndMarked() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        string total = "6";
        int reads = 0;
        shell.DebugInlineReader = (_, _) => { reads++; return Task.FromResult<DebugInlineFrameValues?>(new(1, [Var("count", "3"), Var("total", total)], [])); };
        _ = shell.InlineDebugValues;
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Sample.Run", path, 7);
        var before = await NotesAsync(document);
        Assert.Equal("total = 6", before.At(7)!.Text);
        Assert.False(before.At(7)!.Values.Single().Changed);

        // The user sets total to 99 in the Locals list; the debugger reads the frame again and says so, as its ValuesRefreshed
        // event does after RefreshValuesAsync (raised by the Runtime, which this test cannot do, so the handler is called).
        total = "99";
        shell.DebugInlineValuesRefreshed();
        var after = await NotesAsync(document, before);
        Assert.Equal("total = 99", after.At(7)!.Text);
        Assert.True(after.At(7)!.Values.Single().Changed);
        Assert.Equal("total = 99, count = 3", after.At(5)!.Text);
        Assert.DoesNotContain(after.Lines.Values, note => note.Text.Contains("total = 6", StringComparison.Ordinal));
        Assert.Equal(2, reads);
    });

    [Fact]
    public Task EditingTheStoppedFileMovesTheValuesWithoutReadingAgain() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var (document, path) = await OpenAsync(test, "Inline/Sample.cs", Sample);
        int reads = 0;
        shell.DebugInlineReader = (_, _) => { reads++; return Task.FromResult<DebugInlineFrameValues?>(new(1, [Var("count", "3"), Var("total", "6")], [Var("name", "\"a\"")])); };
        _ = shell.InlineDebugValues;
        shell.Debugger.IsStopped = true;
        var frame = new DebugFrame(1, "Sample.Run", path, 6);
        shell.Debugger.SelectedFrame = frame;
        var before = await NotesAsync(document);
        Assert.Equal("total = 6", before.At(6)!.Text);

        // A comment above the class moves every line down; the stop is still the frame's line, as the debugger reports it.
        document.State.Content = "// note\n" + Sample;
        Assert.Null(document.DebugInlineNotes);
        var after = await NotesAsync(document);
        Assert.Equal("total = 6, count = 3", after.At(6)!.Text);
        Assert.Equal(1, reads);

        // Closing the file takes its values with it.
        Assert.True(await shell.CloseDocumentAsync(document, discardChanges: true));
        Assert.Null(document.DebugInlineNotes);
    });

    [Fact]
    public Task TheEditorReportsTheRoomTheValuesTakeSoTheBlameNoteStartsAfterThem()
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
                    await using var workspace = new WorkspaceClient();
                    var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Sample.cs"), Sample);
                    using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(dispatcher), _ => { });
                    var editor = new EditorSurface { ViewModel = model };
                    var view = editor.InlineValues!;
                    view.Bind(model); // As loading the editor does; there is no window here.
                    Assert.Equal(0, editor.DebugInlineWidth(6));

                    var notes = DebugInlineValues.Compute(Sample, 6, [new("count", "3"), new("total", "6")]);
                    model.DebugInlineNotes = notes;
                    Assert.Same(notes, view.Notes);
                    Assert.True(editor.DebugInlineWidth(6) > 0);
                    Assert.True(editor.DebugInlineWidth(5) > editor.DebugInlineWidth(6)); // Two values take more room than one.
                    Assert.Equal(0, editor.DebugInlineWidth(4));
                    Assert.Equal(0, editor.DebugInlineWidth(7));

                    model.DebugInlineNotes = null;
                    Assert.Null(view.Notes);
                    Assert.Equal(0, editor.DebugInlineWidth(6));
                    view.Bind(null);
                    completion.SetResult();
                }
                catch (Exception exception) { completion.SetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
