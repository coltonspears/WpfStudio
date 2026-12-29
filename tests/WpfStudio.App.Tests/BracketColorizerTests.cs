using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

public sealed class BracketColorizerTests
{
    [Fact]
    public Task PairsFollowTheTextAsItIsEdited() => WpfTest.RunAsync(() => InEditorAsync("Brackets.cs", "Run(\")\", x);", async editor =>
    {
        Assert.True(editor.Brackets.IsCurrent);
        // The bracket in the string has no partner, so the first one's is the last.
        Assert.Equal(10, editor.Brackets.PartnerOf(3));
        Assert.Null(editor.Brackets.PartnerOf(5));

        editor.Document.Insert(0, "  ");
        Assert.False(editor.Brackets.IsCurrent);
        await UntilAsync(() => editor.Brackets.IsCurrent);
        Assert.Equal(12, editor.Brackets.PartnerOf(5));
    }));

    [Fact]
    public Task PairsHaveTheColourOfTheirLevel() => WpfTest.RunAsync(() => InEditorAsync("Brackets.cs", "f(a[0]);", editor =>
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
    public Task AFileWithoutBracketsOfItsOwnHasNone() => WpfTest.RunAsync(() => InEditorAsync("Notes.md", "a (b)", editor =>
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

    private static async Task InEditorAsync(string name, string text, Func<EditorSurface, Task> verify)
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), text);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { }) { Preferences = new(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        var window = new Window { Content = editor, Width = 600, Height = 300, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            WpfTest.Settle();
            await verify(editor);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(25);
        Assert.True(condition());
    }
}
