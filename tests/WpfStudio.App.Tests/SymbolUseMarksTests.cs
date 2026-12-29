using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Tests;

/// <summary>The marks on the uses of the name at the caret follow it, and Ctrl+Shift+Down and Up go from one to the next.</summary>
public sealed class SymbolUseMarksTests
{
    private const string Code = "class A { int one; int two; int Sum() => one + two; }";

    /// <summary>Stands in for the language service: every word like the one at the offset is a use.</summary>
    private sealed class Service
    {
        public int Asked { get; private set; }

        public async Task<IReadOnlyList<SymbolUse>> FindAsync(EditorSurface editor, int offset, CancellationToken token)
        {
            Asked++;
            await Task.Delay(20, token);
            return [.. EditorGuides.WordsLike(editor.Document, offset).Select((word, index) => new SymbolUse(word.Start, word.Length, index == 0))];
        }
    }

    private static Task RunAsync(Func<EditorSurface, SymbolUseMarks, Service, Task> verify, EditorPreferences? preferences = null) =>
        WpfTest.RunAsync(() => EditorTest.InEditorAsync("Uses.cs", Code, async editor =>
        {
            var service = new Service();
            await verify(editor, new SymbolUseMarks(editor, (_, offset, token) => service.FindAsync(editor, offset, token)), service);
        }, preferences));

    [Fact]
    public Task TheUsesOfTheNameAtTheCaretAreMarkedWhileItIsInOneOfThem() => RunAsync(async (editor, marks, service) =>
    {
        editor.CaretOffset = Code.IndexOf("one", StringComparison.Ordinal);
        await EditorTest.UntilAsync(() => marks.Shown.Count == 2);
        Assert.Equal([Code.IndexOf("one", StringComparison.Ordinal), Code.LastIndexOf("one", StringComparison.Ordinal)], marks.Shown.Select(use => use.Start));

        // Another use of the same name needs no new answer, and part of it selected is another matter than the name itself.
        editor.CaretOffset = Code.LastIndexOf("one", StringComparison.Ordinal) + 1;
        Assert.Equal(2, marks.Shown.Count);
        editor.Select(Code.LastIndexOf("one", StringComparison.Ordinal), 3);
        Assert.Equal(2, marks.Shown.Count);
        editor.Select(Code.LastIndexOf("one", StringComparison.Ordinal), 2);
        Assert.Empty(marks.Shown);
        Assert.Equal(1, service.Asked);

        editor.CaretOffset = Code.IndexOf("Sum", StringComparison.Ordinal);
        Assert.Empty(marks.Shown);
        await EditorTest.UntilAsync(() => service.Asked == 2);
        await Task.Delay(100);
        // It is used nowhere else.
        Assert.Empty(marks.Shown);
    });

    [Fact]
    public Task AnEditTakesTheMarksAway() => RunAsync(async (editor, marks, service) =>
    {
        editor.CaretOffset = Code.IndexOf("one", StringComparison.Ordinal);
        await EditorTest.UntilAsync(() => marks.Shown.Count == 2);
        editor.Document.Insert(0, " ");
        Assert.Empty(marks.Shown);
        await EditorTest.UntilAsync(() => marks.Shown.Count == 2);
        Assert.Equal(Code.IndexOf("one", StringComparison.Ordinal) + 1, marks.Shown[0].Start);
        Assert.Equal(2, service.Asked);
    });

    [Fact]
    public Task GoesFromUseToUseAndRoundTheEnd() => RunAsync(async (editor, marks, _) =>
    {
        int first = Code.IndexOf("two", StringComparison.Ordinal), second = Code.LastIndexOf("two", StringComparison.Ordinal);
        // Pressed at once: it goes as soon as the uses are known.
        editor.CaretOffset = first + 1;
        Assert.True(marks.Go(forward: true));
        await EditorTest.UntilAsync(() => editor.CaretOffset == second);
        Assert.True(marks.Go(forward: true));
        Assert.Equal(first, editor.CaretOffset);
        Assert.True(marks.Go(forward: false));
        Assert.Equal(second, editor.CaretOffset);

        editor.CaretOffset = Code.IndexOf('{');
        Assert.False(marks.Go(forward: true));
    });

    [Fact]
    public Task TurnedOffNothingIsAsked() => RunAsync(async (editor, marks, service) =>
    {
        editor.CaretOffset = Code.IndexOf("one", StringComparison.Ordinal);
        await Task.Delay(400);
        Assert.Empty(marks.Shown);
        Assert.Equal(0, service.Asked);
    }, new EditorPreferences(new FontCatalog())
    {
        HighlightUses = false
    });
}
