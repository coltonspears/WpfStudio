using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

/// <summary>Going to a line shows it with the code around it, and does not scroll when it was well in view.</summary>
public sealed class EditorRevealTests
{
    private static readonly string Text = string.Concat(Enumerable.Range(1, 400).Select(line => $"line {line}\n"));

    private static void GoTo(EditorSurface editor, int line)
    {
        editor.ViewModel!.Navigate(editor.Document.GetLineByNumber(line).Offset);
        WpfTest.Settle();
    }

    // The line's place in the view: 0 is its top and 1 its bottom.
    private static double PlaceOf(EditorSurface editor, int line)
    {
        var view = editor.TextArea.TextView;
        return (view.GetVisualTopByDocumentLine(line) - view.VerticalOffset) / view.ActualHeight;
    }

    [Fact]
    public Task ALineOutOfViewIsShownInTheMiddle() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("reveal.txt", Text, editor =>
    {
        GoTo(editor, 200);
        Assert.InRange(PlaceOf(editor, 200), 0.4, 0.6);

        // A few lines on is in view already: the text stays where it is.
        double offset = editor.TextArea.TextView.VerticalOffset;
        GoTo(editor, 202);
        Assert.Equal(offset, editor.TextArea.TextView.VerticalOffset);

        GoTo(editor, 60);
        Assert.InRange(PlaceOf(editor, 60), 0.4, 0.6);
        GoTo(editor, 2);
        Assert.Equal(0, editor.TextArea.TextView.VerticalOffset);
        GoTo(editor, 400);
        Assert.InRange(PlaceOf(editor, 400), 0.5, 0.97);
        return Task.CompletedTask;
    }));

    [Fact]
    public Task AScrollRightAfterTheJumpIsLeftAlone() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("reveal.txt", Text, editor =>
    {
        editor.ViewModel!.Navigate(editor.Document.GetLineByNumber(200).Offset);
        editor.ScrollToVerticalOffset(0);
        WpfTest.Settle();
        Assert.Equal(0, editor.TextArea.TextView.VerticalOffset);
        return Task.CompletedTask;
    }));
}
