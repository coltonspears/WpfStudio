using WpfStudio.App.Features.GridEditor;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Xaml;

namespace WpfStudio.Shell.Tests;

/// <summary>Edit grid rows and columns: opening on the caret's row, Apply as one undo step, a deletion that asks, and a file changed under the form.</summary>
public sealed class GridEditorShellTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static readonly string View =
        $"<Window {Ns}>\n"
        + "  <Grid x:Name=\"Root\">\n"
        + "    <Grid.RowDefinitions>\n"
        + "      <RowDefinition Height=\"Auto\" />\n"
        + "      <RowDefinition />\n"
        + "      <RowDefinition Height=\"Auto\" />\n"
        + "    </Grid.RowDefinitions>\n"
        + "    <Grid.ColumnDefinitions>\n"
        + "      <ColumnDefinition Width=\"120\" />\n"
        + "      <ColumnDefinition />\n"
        + "    </Grid.ColumnDefinitions>\n"
        + "    <TextBlock Text=\"Name\" />\n"
        + "    <TextBox x:Name=\"NameBox\" Grid.Column=\"1\" />\n"
        + "    <ListBox x:Name=\"Items\" Grid.Row=\"1\" Grid.ColumnSpan=\"2\" />\n"
        + "    <Button Content=\"Save\" Grid.Row=\"2\" Grid.Column=\"1\" />\n"
        + "  </Grid>\n"
        + "</Window>\n";

    /// <summary>Opens the view with the caret on <paramref name="marker"/> and counts the edits the editor applies as one undo step each.</summary>
    private static async Task<(EditorViewModel Editor, Func<int> Steps)> OpenAsync(ShellTestContext test, string marker, string? text = null)
    {
        text ??= View;
        var path = await test.CreateFileAsync("Views/MainWindow.xaml", text);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        var steps = 0;
        // What the editor surface does: every call is one Document.RunUpdate, which is one undo step.
        editor.ApplyReplacementSteps = batches =>
        {
            steps++;
            var content = editor.State.Content;
            foreach (var batch in batches) content = WhitespaceCleanup.Apply(content, batch);
            editor.State.Content = content;
            return true;
        };
        editor.State.CaretOffset = text.IndexOf(marker, StringComparison.Ordinal) + 1;
        await test.Shell.OpenGridEditorCommand.ExecuteAsync(null);
        return (editor, () => steps);
    }

    private static async Task WaitForPreviewAsync(GridEditorViewModel form)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (form.IsPlanning)
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the preview");
            await Task.Delay(20);
        }
    }

    private static string Replace(string text, params (string Old, string New)[] replacements)
    {
        foreach (var (old, replacement) in replacements)
        {
            Assert.Equal(1, text.Split(old).Length - 1);
            text = text.Replace(old, replacement, StringComparison.Ordinal);
        }
        return text;
    }

    [Fact]
    public async Task OpensWithTheCaretsRowAndColumnSelectedAndTheCommandInThePalette()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button");
        var form = test.Shell.GridEditor;

        Assert.True(form.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("Grid · Root", form.Title);
        Assert.Contains("4 children", form.Subtitle);
        Assert.Equal([0, 1, 2], form.Rows.Lines.Select(line => line.Position));
        Assert.Equal(2, form.Rows.Selected!.Position);
        Assert.Equal(1, form.Columns.Selected!.Position);
        // The children in each row and column, a span counted in each one it covers.
        Assert.Equal([2, 1, 1], form.Rows.Lines.Select(line => line.ChildCount));
        Assert.Equal([2, 3], form.Columns.Lines.Select(line => line.ChildCount));
        Assert.Equal(GridEditorSizeKind.Auto, form.Rows.Lines[0].SizeOption.Kind);
        Assert.Equal(GridEditorSizeKind.Pixel, form.Columns.Lines[0].SizeOption.Kind);
        Assert.Equal(120, form.Columns.Lines[0].SizeValue);
        await WaitForPreviewAsync(form);
        Assert.False(form.HasChanges);

        // Another overlay opened and closed over it leaves the native preview hidden.
        test.Shell.Palette.OpenCommands();
        test.Shell.Palette.CloseCommand.Execute(null);
        Assert.True(test.Shell.Designer.IsOverlayOpen);

        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal(View, editor.State.Content);
        Assert.Equal(0, steps());

        Assert.True(test.Shell.OpenGridEditorCommand.CanExecute(null));
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">edit grid";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Edit grid rows and columns…" && entry.Category == "WPF");
        test.Shell.Palette.CloseCommand.Execute(null);

        // Only in a XAML editor.
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("Views/MainWindow.xaml.cs", "namespace App;\n"));
        Assert.False(test.Shell.OpenGridEditorCommand.CanExecute(null));
    }

    [Fact]
    public async Task InsertAboveThenApplyWritesEverythingAsOneUndoStep()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<ListBox");
        var form = test.Shell.GridEditor;
        Assert.Equal(1, form.Rows.Selected!.Position);

        form.Rows.InsertBeforeCommand.Execute(null);

        Assert.Equal(4, form.Rows.Lines.Count);
        Assert.Same(form.Rows.Lines[1], form.Rows.Selected);
        Assert.Equal("new", form.Rows.Selected.Origin);
        Assert.Equal("was 1", form.Rows.Lines[2].Origin);
        Assert.Equal([2, 0, 1, 1], form.Rows.Lines.Select(line => line.ChildCount));
        await WaitForPreviewAsync(form);
        Assert.Equal(["ListBox Items moves from row 1 to row 2", "Button \"Save\" moves from row 2 to row 3"], form.Moves);
        Assert.Equal([new GridEditorDiffLine(GridEditorAxis.Rows, true, "<RowDefinition />")], form.Diff);
        Assert.Equal(View, editor.State.Content);

        await form.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, steps());
        Assert.False(form.IsOpen);
        Assert.Equal(Replace(View,
            ("      <RowDefinition />\n", "      <RowDefinition />\n      <RowDefinition />\n"),
            ("<ListBox x:Name=\"Items\" Grid.Row=\"1\"", "<ListBox x:Name=\"Items\" Grid.Row=\"2\""),
            ("Content=\"Save\" Grid.Row=\"2\"", "Content=\"Save\" Grid.Row=\"3\"")), editor.State.Content);
        Assert.Contains("2 children moved", test.Shell.Status);
    }

    [Fact]
    public async Task DeletingARowThatHoldsChildrenAsksWhatHappensToThem()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button");
        var form = test.Shell.GridEditor;

        form.Rows.DeleteCommand.Execute(null);

        var question = Assert.IsType<GridEditorDeleteQuestion>(form.PendingDelete);
        Assert.Contains("Button \"Save\"", question.Question);
        Assert.Equal("Move it to the row above", question.MoveLabel);
        Assert.Equal("Delete it", question.DeleteLabel);
        Assert.Equal(3, form.Rows.Lines.Count);
        Assert.False(form.ApplyCommand.CanExecute(null));
        Assert.False(form.Rows.InsertAfterCommand.CanExecute(null));

        // Cancel keeps the row.
        form.KeepLineCommand.Execute(null);
        Assert.Null(form.PendingDelete);
        Assert.Equal(3, form.Rows.Lines.Count);

        // Move: the Button goes to the row above, and is counted there.
        form.Rows.DeleteCommand.Execute(null);
        form.MoveOrphansCommand.Execute(null);
        Assert.Null(form.PendingDelete);
        Assert.Equal(2, form.Rows.Lines.Count);
        Assert.Equal([2, 2], form.Rows.Lines.Select(line => line.ChildCount));
        await WaitForPreviewAsync(form);
        Assert.Contains("Button \"Save\" moves from row 2, which is deleted, to row 1", form.Moves);

        // A new row has no children, so deleting it does not ask.
        form.Rows.InsertAfterCommand.Execute(null);
        form.Rows.DeleteCommand.Execute(null);
        Assert.Null(form.PendingDelete);
        Assert.Equal(2, form.Rows.Lines.Count);
        form.CancelCommand.Execute(null);
        Assert.Equal(View, editor.State.Content);

        // Delete: the Button goes with its row, in the one undo step.
        await test.Shell.OpenGridEditorCommand.ExecuteAsync(null);
        form.Rows.DeleteCommand.Execute(null);
        form.DeleteOrphansCommand.Execute(null);
        Assert.Equal([2, 1], form.Rows.Lines.Select(line => line.ChildCount));
        await form.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, steps());
        Assert.Equal(Replace(View,
            ("      <RowDefinition Height=\"Auto\" />\n    </Grid.RowDefinitions>", "    </Grid.RowDefinitions>"),
            ("    <Button Content=\"Save\" Grid.Row=\"2\" Grid.Column=\"1\" />\n", "")), editor.State.Content);
        Assert.Contains("1 child deleted", test.Shell.Status);
    }

    [Fact]
    public async Task ApplyRefusesWhenTheFileChangedUnderTheForm()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button");
        var form = test.Shell.GridEditor;
        form.Rows.InsertAfterCommand.Execute(null);

        // The Grid's start tag changed while the form was open.
        var changed = View.Replace("<Grid x:Name=\"Root\">", "<Grid x:Name=\"Root\" Margin=\"4\">", StringComparison.Ordinal);
        editor.State.Content = changed;
        await form.ApplyCommand.ExecuteAsync(null);

        Assert.True(form.IsOpen);
        Assert.Equal(GridEditorPlanner.StaleMessage, form.Message);
        Assert.Equal(0, steps());
        Assert.Equal(changed, editor.State.Content);

        // Text before the Grid moves it: refused as well.
        var moved = "<!-- A note -->\n" + View;
        editor.State.Content = moved;
        await form.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(GridEditorPlanner.StaleMessage, form.Message);
        Assert.Equal(moved, editor.State.Content);

        form.CancelCommand.Execute(null);
        Assert.Equal(0, steps());
    }

    [Fact]
    public async Task CtrlDotOffersARowAboveOrBelowAndOpensTheFormWithItInserted()
    {
        await using var test = new ShellTestContext();
        var (editor, _) = await OpenAsync(test, "<ListBox");
        test.Shell.GridEditor.CancelCommand.Execute(null);
        var state = editor.State;

        XamlRefactoringRequest At(string marker) => new(new XamlCompletionRequest(state.Path, state.Content, state.Content.IndexOf(marker, StringComparison.Ordinal) + 1, state.Version));
        var request = At("<ListBox");
        var offers = await EditorViewModel.GridEditorOffersAsync(request, CancellationToken.None);
        Assert.Equal([GridEditorKinds.InsertRowAboveTitle, GridEditorKinds.InsertRowBelowTitle], offers.Select(offer => offer.Title));
        // Not on the Grid's own tag: there is no row to insert next to.
        Assert.Empty(await EditorViewModel.GridEditorOffersAsync(At("<Grid"), CancellationToken.None));

        await ((IDocumentSessionHost)test.Shell).ApplyXamlRefactoringAsync(editor, new XamlRefactoringItem(offers[1], request, editor.ApplyXamlRefactoringCommand));

        var form = test.Shell.GridEditor;
        Assert.True(form.IsOpen);
        Assert.Equal(4, form.Rows.Lines.Count);
        Assert.Equal(2, form.Rows.Selected!.Position);
        Assert.Equal("new", form.Rows.Selected.Origin);
        form.CancelCommand.Execute(null);
    }
}
