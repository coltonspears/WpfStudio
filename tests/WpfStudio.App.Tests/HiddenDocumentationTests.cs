using System.Windows.Documents;
using System.Windows.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class HiddenDocumentationTests
{
    private const string Code = """
        class Account
        {
            /// <summary>
            /// What is left.
            /// </summary>
            public int Balance { get; }

            /// <summary>Adds to it.</summary>
            [Obsolete]
            public void Add(int amount)
            {
            }
        }
        """;

    [Fact]
    public Task ShouldHideDocumentationTurnedOnTakesTheLinesOutOfSight() => InHidingEditorAsync(editor =>
    {
        Assert.Equal([1, 2, 6, 7, 9, 10, 11, 12, 13], VisibleLines(editor));
        Assert.Equal(Lines(Code), editor.Document.LineCount);
    });

    [Fact]
    public Task ShouldHideDocumentationTheLinesLeftKeepTheirHeight() => InHidingEditorAsync(editor =>
    {
        var view = editor.TextArea.TextView;

        // Line 7 is empty and the comment behind it is hidden.
        Assert.All(VisibleLines(editor), line => Assert.Equal(view.DefaultLineHeight, view.GetVisualLine(line).Height, 1));
    });

    [Fact]
    public Task ShouldHideDocumentationTurnedOffShowsThemAgain() => InHidingEditorAsync(editor =>
    {
        var preferences = Assert.IsType<EditorPreferences>(editor.ViewModel?.Preferences);
        preferences.ShouldHideDocumentation = false;
        WpfTest.Settle();

        Assert.Equal(Enumerable.Range(1, Lines(Code)), VisibleLines(editor));
    });

    [Fact]
    public Task ToggleHiddenCommentOpensItWithTheCaretAtItsWords() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = Offset(editor, "public int");

        Assert.True(editor.ToggleDocumentationAtCaret());
        WpfTest.Settle();

        Assert.Equal(Offset(editor, "What is left"), editor.CaretOffset);
        Assert.Equal([1, 2, 3, 4, 5, 6], VisibleLines(editor).Take(6));
    });

    [Fact]
    public Task ToggleOpenCommentHidesItAndLeavesTheCaretAtTheDeclaration() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = Offset(editor, "What is left");

        Assert.True(editor.ToggleDocumentationAtCaret());
        WpfTest.Settle();

        Assert.Equal(Offset(editor, "public int"), editor.CaretOffset);
        Assert.DoesNotContain(4, VisibleLines(editor));
    });

    [Fact]
    public Task CaretMovedIntoACommentOpensIt() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = Offset(editor, "Adds to it");
        WpfTest.Settle();

        Assert.Contains(8, VisibleLines(editor));
        Assert.DoesNotContain(4, VisibleLines(editor));
    });

    [Fact]
    public Task CaretAtTheEndOfTheLineBeforeStaysOnThatLine() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = editor.Document.GetLineByNumber(2).Offset;
        EditingCommands.MoveToLineEnd.Execute(null, editor.TextArea);
        WpfTest.Settle();

        Assert.Equal(2, editor.TextArea.Caret.Line);
        Assert.DoesNotContain(3, VisibleLines(editor));
    });

    [Fact]
    public Task CaretMovedRightPassesTheCommentInOneStep() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = editor.Document.GetLineByNumber(2).EndOffset;
        EditingCommands.MoveRightByCharacter.Execute(null, editor.TextArea);

        Assert.Equal(editor.Document.GetLineByNumber(6).Offset, editor.CaretOffset);
    });

    [Fact]
    public Task CaretMovedRightPassesTheMarkInOneStep() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = editor.Document.GetLineByNumber(6).EndOffset;
        EditingCommands.MoveRightByCharacter.Execute(null, editor.TextArea);

        Assert.Equal(editor.Document.GetLineByNumber(7).Offset, editor.CaretOffset);
    });

    [Theory]
    [InlineData(6, false)]
    [InlineData(2, true)]
    public Task DeletingIntoACommentOpensItAndDeletesNothing(int line, bool isForward) => InHidingEditorAsync(editor =>
    {
        var place = editor.Document.GetLineByNumber(line);
        editor.CaretOffset = isForward ? place.EndOffset : place.Offset;

        (isForward ? EditingCommands.Delete : EditingCommands.Backspace).Execute(null, editor.TextArea);
        WpfTest.Settle();

        Assert.Equal(Code, editor.Text);
        Assert.Contains(4, VisibleLines(editor));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeletingASelectedLineShowsTheCommentBelowItFirst(bool isForward) => InHidingEditorAsync(editor =>
    {
        var command = isForward ? EditingCommands.Delete : EditingCommands.Backspace;
        editor.CaretOffset = editor.Document.GetLineByNumber(2).Offset;
        EditingCommands.SelectDownByLine.Execute(null, editor.TextArea);
        var selected = editor.SelectedText;

        command.Execute(null, editor.TextArea);
        WpfTest.Settle();

        Assert.Contains("What is left", selected);
        Assert.Equal(Code, editor.Text);
        Assert.Equal(selected, editor.SelectedText);
        Assert.Contains(4, VisibleLines(editor));

        command.Execute(null, editor.TextArea);

        Assert.DoesNotContain("What is left", editor.Text);
    });

    [Fact]
    public Task DeletingASelectedMemberTakesItsCommentAlong() => InHidingEditorAsync(editor =>
    {
        var start = editor.Document.GetLineByNumber(2).EndOffset;
        editor.Select(start, editor.Document.GetLineByNumber(6).EndOffset - start);

        EditingCommands.Delete.Execute(null, editor.TextArea);

        Assert.DoesNotContain("What is left", editor.Text);
        Assert.DoesNotContain("Balance", editor.Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReplacingOrCuttingASelectionShowsTheCommentInItFirst(bool isPaste) => InHidingEditorAsync(editor =>
    {
        var start = editor.Document.GetLineByNumber(2).Offset;
        editor.Select(start, editor.Document.GetLineByNumber(6).Offset - start);

        Assert.True(editor.Documentation.OpenBeforeDeleting(isPaste ? ApplicationCommands.Paste : ApplicationCommands.Cut));
        WpfTest.Settle();

        Assert.Contains(4, VisibleLines(editor));
    });

    [Fact]
    public Task DeletingASelectionJustAfterTheDeclarationWentShowsTheCommentFirst() => InHidingEditorAsync(editor =>
    {
        var declaration = editor.Document.GetLineByNumber(6);
        editor.Document.Remove(declaration.Offset, declaration.TotalLength);
        editor.SelectAll();

        Assert.True(editor.Documentation.OpenBeforeDeleting(EditingCommands.Delete));
    });

    [Fact]
    public Task CopyingASelectionLeavesTheCommentInItHidden() => InHidingEditorAsync(editor =>
    {
        editor.SelectAll();

        Assert.False(editor.Documentation.OpenBeforeDeleting(ApplicationCommands.Copy));
    });

    [Fact]
    public Task MovingALinePastACommentOpensItFirst() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = Offset(editor, "public int");

        editor.MoveLines(up: true);
        WpfTest.Settle();

        Assert.Equal(Code, editor.Text);
        Assert.Contains(4, VisibleLines(editor));
    });

    [Fact]
    public Task TypingOnTheLineBeforeKeepsTheCommentHidden() => InHidingEditorAsync(editor =>
    {
        editor.Document.Insert(editor.Document.GetLineByNumber(2).EndOffset, " // note\r\n    int _a;");
        WpfTest.Settle();

        Assert.Equal([1, 2, 3, 7, 8], VisibleLines(editor).Take(5));
    });

    [Fact]
    public Task DeletedDeclarationShowsTheCommentThatIsLeft() => InHidingEditorAsync(async editor =>
    {
        var declaration = editor.Document.GetLineByNumber(6);
        editor.Document.Remove(declaration.Offset, declaration.TotalLength);

        await EditorTest.UntilAsync(() => VisibleLines(editor).Contains(4));
    });

    [Fact]
    public Task LinePutBetweenShowsTheCommentThatIsNowAboveIt() => InHidingEditorAsync(async editor =>
    {
        editor.Document.Insert(editor.Document.GetLineByNumber(6).Offset, "    public int Other { get; }\r\n");

        await EditorTest.UntilAsync(() => VisibleLines(editor).Contains(4));
    });

    [Fact]
    public Task CommentThatIsBeingWrittenStays() => InHidingEditorAsync(async editor =>
    {
        editor.Document.Insert(editor.Document.GetLineByNumber(7).Offset, "    /// Words\r\n    int _b;\r\n");
        editor.CaretOffset = Offset(editor, "Words");

        await EditorTest.UntilAsync(() => editor.Documentation.AboveLine(editor.Document.GetLineByNumber(8)) is not null);
        Assert.Contains(7, VisibleLines(editor));
    });

    [Fact]
    public Task FoldedBodyBehindADeclarationKeepsItsMark() => InHidingEditorAsync(editor =>
    {
        editor.CaretOffset = Offset(editor, "public void");
        Assert.True(editor.ToggleFoldAtCaret());
        WpfTest.Settle();

        var line = editor.TextArea.TextView.GetVisualLine(10);

        Assert.Equal(12, line.LastDocumentLine.LineNumber);
        Assert.Equal(0, line.Elements.Last().DocumentLength);
    });

    private static Task InHidingEditorAsync(Action<EditorSurface> verify) => InHidingEditorAsync(editor =>
    {
        verify(editor);

        return Task.CompletedTask;
    });

    private static Task InHidingEditorAsync(Func<EditorSurface, Task> verify) => WpfTest.RunAsync(() =>
    {
        var preferences = new EditorPreferences(new FontCatalog()) { ShouldHideDocumentation = true };

        return EditorTest.InEditorAsync("Account.cs", Code, verify, preferences);
    });

    private static int[] VisibleLines(EditorSurface editor)
    {
        editor.TextArea.TextView.EnsureVisualLines();

        return [.. editor.TextArea.TextView.VisualLines.Select(line => line.FirstDocumentLine.LineNumber)];
    }

    private static int Offset(EditorSurface editor, string text) => editor.Text.IndexOf(text, StringComparison.Ordinal);

    private static int Lines(string text) => text.Split('\n').Length;
}
