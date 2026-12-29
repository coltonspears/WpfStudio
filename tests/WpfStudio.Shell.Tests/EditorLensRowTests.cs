using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>The rows above declarations are there when a file is first drawn, so the code does not move once they get their text.</summary>
public sealed class EditorLensRowTests
{
    private const string Source = "namespace App;\n\n/// <summary>A thing.</summary>\n[Serializable]\npublic class Thing\n{\n    public int Size { get; set; }\n\n    public void Run()\n    {\n    }\n}\n";
    // The lines the rows are above: the class with its attribute, Size and Run.
    private static readonly int[] Rows = [4, 7, 9];

    private static CodeLensEntry Entry(string source, string name, int line, bool counted = true, int references = 2) =>
        new(line, source.IndexOf(name, StringComparison.Ordinal), name, references, 0, StartLine: line, EndLine: line, Counted: counted);
    private static CodeLensResult Counts(EditorViewModel model, bool counted = true) => new(model.State.Version,
        [Entry(model.State.Content, "Thing\n", 4), Entry(model.State.Content, "Size", 7, counted), Entry(model.State.Content, "Run", 9, counted)], counted);

    [Fact]
    public Task CodeStaysInPlaceWhenTheCountsArrive() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        var drawn = Tops(editor);
        Assert.Equal(Rows, LinesWithRoom(editor));
        Assert.DoesNotContain(Texts(editor), text => text.Contains("reference", StringComparison.Ordinal));
        Assert.Equal(3, Bars(editor));

        model.ShowCounts(Counts(model));

        Assert.Equal(drawn, Tops(editor));
        Assert.Equal(3, Texts(editor).Count(text => text == "2 references"));
        Assert.Equal(0, Bars(editor));
    });

    [Fact]
    public Task ADeclarationThatWasNotCountedInTimeKeepsItsRow() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        var drawn = Tops(editor);
        model.ShowCounts(Counts(model, counted: false));
        Assert.Equal(drawn, Tops(editor));
        Assert.Equal(["2 references", "– references", "– references"], Texts(editor).Where(text => text.Contains("reference", StringComparison.Ordinal)));
    });

    [Fact]
    public Task RoomFollowsEditsMadeBeforeTheCountsArrive() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        editor.Document.Insert(0, "// One more line.\n");
        Assert.Equal(Rows.Select(line => line + 1), LinesWithRoom(editor));
        // The counts asked for before the edit describe other text.
        model.ShowCounts(new(0, [], true));
        Assert.Equal(Rows.Select(line => line + 1), LinesWithRoom(editor));
    });

    [Fact]
    public Task RoomStaysWhenAnEditReplacesTheStartOfADeclaration() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        var drawn = Tops(editor);
        int size = Source.IndexOf("public int Size", StringComparison.Ordinal);
        editor.Document.Replace(size, "public".Length, "internal");
        Assert.Equal(drawn, Tops(editor));
        // All of them in one go, as when a word is replaced throughout the file.
        using (editor.Document.RunUpdate())
            foreach (var name in new[] { "void Run", "int Size", "class Thing" })
            {
                int end = editor.Text.IndexOf(name, StringComparison.Ordinal), start = editor.Text.LastIndexOfAny([' ', '\n'], end - 2) + 1;
                editor.Document.Replace(start, end - start, "private ");
            }
        Assert.Equal(drawn, Tops(editor));
        // A declaration that is gone needs no room.
        editor.Document.Remove(size, editor.Text.IndexOf("private void Run", StringComparison.Ordinal) - size);
        Assert.Equal([4, 7], LinesWithRoom(editor));
    });

    [Fact]
    public Task ARowStaysWhileTheDeclarationBelowItIsTypedOver() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        model.ShowCounts(Counts(model));
        var drawn = Tops(editor);
        void Same()
        {
            Assert.Equal(drawn, Tops(editor));
            Assert.Equal(3, Texts(editor).Count(text => text == "2 references"));
        }
        void Type(int offset, string text)
        {
            foreach (var character in text) { editor.Document.Insert(offset++, character.ToString()); Same(); }
        }
        // Typed over a selection, the first character replaces the old text.
        int size = Source.IndexOf("Size", StringComparison.Ordinal);
        editor.Document.Replace(size, "Size".Length, "L"); Same();
        Type(size + 1, "ength");
        int asked = -1;
        model.CodeLensRequested += (_, position) => asked = position;
        Click(Descendants<TextBlock>(editor.TextArea.TextView).Where(block => block.Text == "2 references").ElementAt(1));
        Assert.Equal(size, asked);

        // Deleted from its end, and typed anew.
        for (int end = size + "Length".Length; end > size; end--) { editor.Document.Remove(end - 1, 1); Same(); }
        Type(size, "Width");

        // What the declarations start with: an attribute and a modifier.
        foreach (var (old, text) in new[] { ("[Serializable]", "[Obsolete]"), ("public int", "internal int") })
        {
            int start = editor.Text.IndexOf(old, StringComparison.Ordinal);
            editor.Document.Replace(start, old.Length, text[..1]); Same();
            Type(start + 1, text[1..]);
        }
    });

    [Fact]
    public Task RoomStaysWhenAnEditReplacesWholeDeclarations() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        model.ShowCounts(Counts(model));
        var drawn = Tops(editor);
        // As a refactoring or another program changes a file: one edit, from the first difference to the last.
        model.State.Content = Source.Replace("public", "internal", StringComparison.Ordinal);
        Assert.Equal(drawn, Tops(editor));
        model.ShowCounts(Counts(model));
        Assert.Equal(drawn, Tops(editor));
        Assert.Equal(3, Texts(editor).Count(text => text == "2 references"));

        // A declaration that is gone takes its row along at once, and those left keep theirs.
        var size = editor.Document.GetLineByNumber(7);
        editor.Document.Remove(size.Offset, size.TotalLength);
        Assert.Equal([4, 8], LinesWithRoom(editor));
        Assert.Equal(2, Texts(editor).Count(text => text == "2 references"));
    });

    [Fact]
    public Task AnEditedFileKeepsItsRowsWhenItsTabIsShownAgain() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        model.ShowCounts(Counts(model));
        var drawn = Tops(editor);
        editor.Document.Insert(Source.IndexOf("Size", StringComparison.Ordinal), "New"); // Its counts are for the text before this.
        editor.ViewModel = null;
        editor.ViewModel = model;
        Assert.Equal(drawn, Tops(editor));
        Assert.Equal(3, Bars(editor));
    });

    [Fact]
    public Task FilesWithoutCountsGetNoRoom() => WithEditorAsync(Source, inWorkspace: () => false, (editor, model) =>
    {
        Assert.Empty(LinesWithRoom(editor));
        model.ShowCodeLens = false;
        model.ShowCodeLens = true;
        Assert.Empty(LinesWithRoom(editor));
    });

    [Fact]
    public Task RoomIsGivenBackWhenTheFileTurnsOutToBeInNoProject()
    {
        bool loading = true;
        return WithEditorAsync(Source, inWorkspace: () => loading, async (editor, model) =>
        {
            Assert.Equal(Rows, LinesWithRoom(editor));
            loading = false;
            await AnalyzeAsync(model);
            Assert.Empty(LinesWithRoom(editor));
        });
    }

    [Fact]
    public Task BarsGoWhenTheCountsCannotBeHadButTheRoomStays() => WithEditorAsync(Source, inWorkspace: () => true, async (editor, model) =>
    {
        var drawn = Tops(editor);
        await AnalyzeAsync(model); // There is no language worker in this test.
        Assert.True(model.CodeLensFailed);
        Assert.Equal(0, Bars(editor));
        Assert.Equal(drawn, Tops(editor));
    });

    [Fact]
    public Task AnOvertakenAnalysisDoesNotHideTheBars() => WithEditorAsync(Source, inWorkspace: () => true, async (editor, model) =>
    {
        _ = model.RefreshAnalysisAsync(); // Without a worker it posts that there will be no counts.
        editor.Document.Insert(0, "// One more line.\n"); // This text is analyzed next, and may get them.
        await Dispatcher.Yield(DispatcherPriority.DataBind);
        Assert.False(model.CodeLensFailed);
        Assert.Equal(3, Bars(editor));
    });

    /// <summary>The counts wait for the projects, which take much longer to load than Git takes to answer.</summary>
    [Fact]
    public async Task TheAuthorIsShownBeforeTheCounts()
    {
        using var repository = await GitIntegrationTests.Fixture.CreateAsync();
        await File.WriteAllTextAsync(repository.File("Thing.cs"), Source);
        await repository.InitialCommitAsync();
        await WithEditorAsync(Source, inWorkspace: () => true, async (editor, model) =>
        {
            var drawn = Tops(editor);
            await model.RefreshGitAsync(repository.Service);
            for (var waited = Stopwatch.StartNew(); model.Blame.Count == 0; await Task.Delay(20)) Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "Git did not answer.");
            Assert.Null(model.CurrentCodeLenses);
            Assert.Equal(3, Authors());
            // Beside a bar for each count, unless the model has found out by now that this test has no worker to count them.
            Assert.Equal(model.CodeLensFailed ? 0 : 3, Bars(editor));
            Assert.Equal(drawn, Tops(editor));

            // Until Git has read the edited text, the rows keep what they said.
            editor.Document.Insert(0, "// One more line.\n");
            Assert.Equal(3, Authors());
            editor.Document.Remove(0, "// One more line.\n".Length);

            model.ShowCounts(Counts(model));
            Assert.Equal(3, Authors());
            Assert.Equal(0, Bars(editor));
            Assert.Equal(drawn, Tops(editor));

            int Authors() => Texts(editor).Count(text => text.Contains("WpfStudio test", StringComparison.Ordinal));
        }, repository.File("Thing.cs"));
    }

    [Fact]
    public async Task RoomStaysWhenTheGitHistoryCannotBeRead()
    {
        using var repository = await GitIntegrationTests.Fixture.CreateAsync();
        await File.WriteAllTextAsync(repository.File("Thing.cs"), Source);
        await repository.InitialCommitAsync();
        await repository.RunAsync("config", "blame.ignoreRevsFile", "missing"); // Only blame reads it, and fails.
        await WithEditorAsync(Source, inWorkspace: () => true, async (editor, model) =>
        {
            async Task UntilAsync(Func<bool> condition)
            {
                for (var waited = Stopwatch.StartNew(); !condition(); await Task.Delay(20)) Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "Git did not answer.");
            }
            var reading = model.RefreshGitAsync(repository.Service);
            model.ShowCodeLens = false; // Only the history is left to show.
            var drawn = Tops(editor);
            Assert.Equal(Rows, LinesWithRoom(editor));
            Assert.Equal(3, Bars(editor));
            await reading;
            Assert.True(model.AwaitsBlame);
            await UntilAsync(() => !model.AwaitsBlame);

            Assert.Empty(model.Blame);
            Assert.Equal(0, Bars(editor));
            Assert.Equal(drawn, Tops(editor));
            model.ShowCounts(Counts(model)); // The declarations, whose rows have nothing to say.
            Assert.Equal(drawn, Tops(editor));

            await repository.RunAsync("config", "--unset", "blame.ignoreRevsFile");
            editor.Document.Insert(Source.Length, "// The next edit tries again.\n");
            await UntilAsync(() => model.Blame.Count > 0);
            Assert.Equal(3, Texts(editor).Count(text => text.Contains("WpfStudio test", StringComparison.Ordinal)));
            Assert.Equal(drawn, Tops(editor).Take(drawn.Length));
        }, repository.File("Thing.cs"));
    }

    [Fact]
    public Task TurningTheRowsOnAndOffMakesAndTakesTheRoom() => WithEditorAsync(Source, inWorkspace: () => true, (editor, model) =>
    {
        model.ShowInlineBlame = false;
        Assert.Equal(Rows, LinesWithRoom(editor));
        model.ShowCodeLens = false;
        Assert.Empty(LinesWithRoom(editor));
        // With the counts off a row only holds Git history, and Git has not been asked about this file.
        model.ShowInlineBlame = true;
        Assert.Empty(LinesWithRoom(editor));
        model.ShowCodeLens = true;
        Assert.Equal(Rows, LinesWithRoom(editor));
    });

    private static async Task AnalyzeAsync(EditorViewModel model)
    {
        await model.RefreshAnalysisAsync();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // Its outcome is posted.
    }
    private static void Draw(EditorSurface editor) { editor.UpdateLayout(); editor.TextArea.TextView.EnsureVisualLines(); }
    private static double[] Tops(EditorSurface editor)
    {
        Draw(editor);
        return editor.TextArea.TextView.VisualLines.Select(line => line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop)).ToArray();
    }
    private static IEnumerable<int> LinesWithRoom(EditorSurface editor)
    {
        Draw(editor);
        var view = editor.TextArea.TextView;
        return view.VisualLines.Where(line => line.Height > view.DefaultLineHeight * 1.5).Select(line => line.FirstDocumentLine.LineNumber).ToArray();
    }
    private static IEnumerable<string> Texts(EditorSurface editor) { Draw(editor); return Descendants<TextBlock>(editor.TextArea.TextView).Select(block => block.Text).ToArray(); }
    private static void Click(UIElement element)
    {
        foreach (var released in new[] { false, true })
            element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = released ? UIElement.MouseLeftButtonUpEvent : UIElement.MouseLeftButtonDownEvent });
    }
    private static int Bars(EditorSurface editor) { Draw(editor); return Descendants<Border>(editor.TextArea.TextView).Count(bar => bar.Width > 0); }

    private static IEnumerable<T> Descendants<T>(DependencyObject owner) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(owner); index++)
        {
            var child = VisualTreeHelper.GetChild(owner, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static Task WithEditorAsync(string source, Func<bool> inWorkspace, Action<EditorSurface, EditorViewModel> test) =>
        WithEditorAsync(source, inWorkspace, (editor, model) => { test(editor, model); return Task.CompletedTask; });

    private static Task WithEditorAsync(string source, Func<bool> inWorkspace, Func<EditorSurface, EditorViewModel, Task> test, string? path = null)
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
                    var state = new DocumentState(path ?? Path.Combine(Path.GetTempPath(), "Thing.cs"), source);
                    using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(dispatcher), _ => { }) { IsInWorkspace = inWorkspace };
                    var editor = new EditorSurface { ViewModel = model };
                    var window = new Window { Content = editor, Width = 600, Height = 500, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -4000, Top = -4000 };
                    window.Show();
                    try { await test(editor, model); }
                    finally { window.Close(); }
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
