using System.Windows;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Git;
using WpfStudio.Core.Text;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Growing a selection, going through problems, and the marks beside the scroll bar, in a real editor without a window.</summary>
public sealed class EditorNavigationAidTests
{
    private static Task WithEditorAsync(string name, string source, Func<EditorSurface, EditorViewModel, Task> test) => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), source.Replace("|", ""));
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { }) { Preferences = new EditorPreferences(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        if (source.Contains('|')) editor.CaretOffset = source.IndexOf('|');
        await test(editor, model);
    });

    [Fact]
    public Task SelectionGrowsAndShrinksBackToTheCaret() => WithEditorAsync("Grow.xaml", "<Grid><TextBlock Text=\"Some wo|rds\" /></Grid>", async (editor, _) =>
    {
        int caret = editor.CaretOffset;
        var seen = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            await editor.ResizeSelectionAsync(extend: true);
            seen.Add(editor.SelectedText);
        }
        Assert.Equal(["words", "Some words", "Text=\"Some words\"", "<TextBlock Text=\"Some words\" />"], seen);
        await editor.ResizeSelectionAsync(extend: false);
        Assert.Equal("Text=\"Some words\"", editor.SelectedText);
        for (int i = 0; i < 5; i++) await editor.ResizeSelectionAsync(extend: false);
        Assert.Equal((0, caret), (editor.SelectionLength, editor.CaretOffset));

        // A selection made by hand is where the next one starts, and there is nothing to shrink back to from it.
        editor.Select(1, 4);
        await editor.ResizeSelectionAsync(extend: false);
        Assert.Equal("Grid", editor.SelectedText);
        await editor.ResizeSelectionAsync(extend: true);
        Assert.Equal("<Grid>", editor.SelectedText);
        await editor.ResizeSelectionAsync(extend: false);
        Assert.Equal("Grid", editor.SelectedText);
    });

    [Fact]
    public Task SelectionGrowsWithoutALanguageService() => WithEditorAsync("Grow.json", "{ \"tags\": [1, 2|2] }", async (editor, _) =>
    {
        await editor.ResizeSelectionAsync(extend: true);
        Assert.Equal("22", editor.SelectedText);
        await editor.ResizeSelectionAsync(extend: true);
        Assert.Equal("1, 22", editor.SelectedText);
        // An edit ends the walk: what was selected before it is no longer there to go back to.
        editor.Document.Insert(0, " ");
        await editor.ResizeSelectionAsync(extend: false);
        Assert.Equal("1, 22", editor.SelectedText);
    });

    private static WorkspaceDiagnostic Problem(string severity, int start, string message = "Wrong") => new("X1", message, severity, "Issues.txt", 1, 1, start, 1);

    [Fact]
    public Task ProblemsAreVisitedInOrderAndRoundTheEnd() => WithEditorAsync("Issues.txt", "|one\ntwo\nthree\nfour\n", (editor, model) =>
    {
        Assert.False(model.GoToIssue(forward: true));
        model.Diagnostics.ReplaceAll([Problem("Info", 1), Problem("Warning", 14), Problem("Error", 4, "Broken")]);
        Assert.True(model.GoToIssue(forward: true));
        Assert.Equal(4, editor.CaretOffset);
        Assert.Equal("Error X1: Broken", model.LanguageStatus);
        model.GoToIssue(forward: true);
        Assert.Equal(14, editor.CaretOffset);
        model.GoToIssue(forward: true);
        Assert.Equal(4, editor.CaretOffset);
        model.GoToIssue(forward: false);
        Assert.Equal(14, editor.CaretOffset);

        model.Diagnostics.ReplaceAll([Problem("Info", 1)]);
        Assert.True(model.GoToIssue(forward: true));
        Assert.Equal(1, editor.CaretOffset);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheWholeFilesProblemsAndOccurrencesAreMarked() => WithEditorAsync("Marks.txt", "count one\ntwo\ncount, counter\nfour\n", (editor, model) =>
    {
        int raised = 0;
        editor.MarkersChanged += () => raised++;
        model.Diagnostics.ReplaceAll([Problem("Warning", 10, "Second"), Problem("Error", 11, "First"), Problem("Info", 900)]);
        Assert.Equal(1, raised);
        var mark = Assert.Single(editor.Marks());
        Assert.Equal(new EditorMark(EditorMarkKind.Error, 2, 2, 11, "Line 2: First\nSecond"), mark);

        editor.Select(0, 5);
        Assert.Equal([1, 3], editor.Marks().Where(item => item.Kind == EditorMarkKind.Occurrence).Select(item => item.FirstLine));
        Assert.Equal("Line 3: count, counter", editor.Marks().Last(item => item.Kind == EditorMarkKind.Occurrence).Text);
        return Task.CompletedTask;
    });

    [Fact]
    public void ChangesSayWhichLinesAndStayInsideTheFile()
    {
        var marks = EditorMarks.Changes([new(LineChangeKind.Added, 2, 3, ""), new(LineChangeKind.Deleted, 6, 0, "gone"), new(LineChangeKind.Modified, 1, 1, "old")], 5, line => line * 10).ToArray();
        Assert.Equal(new(EditorMarkKind.Added, 2, 4, 20, "Added lines 2 to 4 since the last commit"), marks[0]);
        Assert.Equal(new(EditorMarkKind.Deleted, 5, 5, 50, "Lines removed at line 5 since the last commit"), marks[1]);
        Assert.Equal(new(EditorMarkKind.Modified, 1, 1, 10, "Changed line 1 since the last commit"), marks[2]);
    }

    [Fact]
    public Task TheBarFindsTheMarkUnderThePointerAndFollowsTheSetting() => WithEditorAsync("Bar.txt", string.Join("\n", Enumerable.Range(1, 400).Select(number => "line " + number)), (editor, model) =>
    {
        var bar = new EditorMarkerBar { Editor = editor };
        var panel = new System.Windows.Controls.DockPanel { Width = 400, Height = 300 };
        System.Windows.Controls.DockPanel.SetDock(bar, System.Windows.Controls.Dock.Right);
        panel.Children.Add(bar);
        panel.Children.Add(editor);
        var window = new Window { Content = panel, Width = 420, Height = 340, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -4000, Top = -4000 };
        window.Show();
        try
        {
            window.UpdateLayout();
            int halfway = editor.Document.GetLineByNumber(201).Offset;
            model.Diagnostics.ReplaceAll([Problem("Warning", halfway, "Halfway")]);
            Assert.Equal("Line 201: Halfway", bar.MarkAt(bar.ActualHeight / 2)?.Text);
            Assert.Null(bar.MarkAt(bar.ActualHeight / 4));
            model.Preferences!.ShowMarkerBar = false;
            Assert.Equal(Visibility.Collapsed, bar.Visibility);
            model.Preferences.ShowMarkerBar = true;
            Assert.Equal(Visibility.Visible, bar.Visibility);
        }
        finally
        {
            window.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task APostfixTemplateReplacesTheExpressionInOneUndoStep() => WithEditorAsync("Postfix.cs", "class C\n{\n    void M()\n    {\n        orders.fore|\n    }\n}", (editor, _) =>
    {
        var before = editor.Text;
        int start = before.IndexOf("orders", StringComparison.Ordinal);
        editor.InsertSnippet(new CodeSnippet("foreach", "", ".cs", "foreach (var $item=order$ in orders)\n{\n    $end$\n}"), start, editor.CaretOffset - start);
        Assert.Equal("class C\n{\n    void M()\n    {\n        foreach (var order in orders)\n        {\n            \n        }\n    }\n}", editor.Text.Replace("\r\n", "\n"));
        editor.Undo();
        Assert.Equal(before, editor.Text);
        return Task.CompletedTask;
    });

    private static Task OnDispatcherAsync(Func<Task> action)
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
                    await action();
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
}
