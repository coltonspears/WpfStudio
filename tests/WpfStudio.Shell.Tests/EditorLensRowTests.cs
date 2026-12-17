using System.Windows;
using System.Windows.Controls;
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

    private static Task WithEditorAsync(string source, Func<bool> inWorkspace, Func<EditorSurface, EditorViewModel, Task> test)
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
                    var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Thing.cs"), source);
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
