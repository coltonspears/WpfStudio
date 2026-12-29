using System.Windows.Media;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class BracketColorizerTests
{
    [Fact]
    public Task PairsFollowTheTextAsItIsEdited() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Brackets.cs", "Run(\")\", x);", async editor =>
    {
        Assert.True(editor.Brackets.IsCurrent);
        // The bracket in the string has no partner, so the first one's is the last.
        Assert.Equal(10, editor.Brackets.PartnerOf(3));
        Assert.Null(editor.Brackets.PartnerOf(5));

        editor.Document.Insert(0, "  ");
        Assert.False(editor.Brackets.IsCurrent);
        await EditorTest.UntilAsync(() => editor.Brackets.IsCurrent);
        Assert.Equal(12, editor.Brackets.PartnerOf(5));
    }));

    [Fact]
    public Task PairsHaveTheColourOfTheirLevel() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Brackets.cs", "f(a[0]);", editor =>
    {
        Brush outer = Brushes.Gold, inner = Brushes.Orchid;
        editor.Resources["BracketLevel1Brush"] = outer;
        editor.Resources["BracketLevel2Brush"] = inner;
        editor.TextArea.TextView.Redraw();
        WpfTest.Settle();
        Assert.Equal([outer, inner, inner, outer], Colours(editor, 1, 3, 5, 6));
        editor.ViewModel!.Preferences!.ColourBracketPairs = false;
        WpfTest.Settle();
        Assert.DoesNotContain(outer, Colours(editor, 1, 3, 5, 6));
        return Task.CompletedTask;
    }));

    [Fact]
    public Task AFileWithoutBracketsOfItsOwnHasNone() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Notes.md", "a (b)", editor =>
    {
        Assert.Null(editor.Brackets.PartnerOf(2));
        return Task.CompletedTask;
    }));

    private static Brush?[] Colours(EditorSurface editor, params int[] offsets)
    {
        var elements = editor.TextArea.TextView.GetVisualLine(1).Elements;
        return
        [
            .. offsets.Select(offset => elements.First(element => element.RelativeTextOffset <= offset && offset < element.RelativeTextOffset + element.DocumentLength)
                .TextRunProperties.ForegroundBrush)
        ];
    }
}
