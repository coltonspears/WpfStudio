using WpfStudio.App.Controls;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

/// <summary>Typing over the name of one tag of a XAML element.</summary>
public sealed class LinkedTagsTests
{
    private const string Page = "<Page>\r\n    <Grid>\r\n        <Button />\r\n    </Grid>\r\n</Page>\r\n";

    [Fact]
    public Task TheOtherTagFollowsAndIsUndoneWithIt() => WpfTest.RunAsync(async () =>
    {
        await EditorTest.InEditorAsync("Linked.xaml", Page, editor =>
        {
            // Backspaces to nothing, then another name.
            editor.CaretOffset = Page.IndexOf("Grid", StringComparison.Ordinal) + 4;
            for (var count = 0; count < 4; count++) editor.Document.Remove(editor.CaretOffset - 1, 1);
            Assert.Equal(Page.Replace("Grid", ""), editor.Text);
            foreach (var letter in "Border") Type(editor, letter.ToString());
            Assert.Equal(Page.Replace("Grid", "Border"), editor.Text);

            editor.Undo();
            Assert.Equal(Page.Replace("Grid", "Borde"), editor.Text);
            while (editor.CanUndo) editor.Undo();
            Assert.Equal(Page, editor.Text);
            while (editor.CanRedo) editor.Redo();
            Assert.Equal(Page.Replace("Grid", "Border"), editor.Text);

            // From the end tag, over a selection.
            var end = editor.Text.IndexOf("</Border", StringComparison.Ordinal) + 2;
            editor.Select(end, 6);
            editor.CaretOffset = end + 6;
            editor.Document.Replace(end, 6, "Canvas");
            Assert.Equal(Page.Replace("Grid", "Canvas"), editor.Text);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task AnAttributeEndsTheNameAndTheSettingTurnsItOff() => WpfTest.RunAsync(async () =>
    {
        var preferences = new EditorPreferences(new FontCatalog());
        await EditorTest.InEditorAsync("Linked.xaml", Page, editor =>
        {
            editor.CaretOffset = Page.IndexOf("Grid", StringComparison.Ordinal) + 4;
            Type(editor, " ");
            Type(editor, "T");
            Assert.Equal(Page.Replace("<Grid", "<Grid T"), editor.Text);

            preferences.LinkXamlTags = false;
            editor.CaretOffset = editor.Text.IndexOf("Page", StringComparison.Ordinal) + 4;
            Type(editor, "s");
            Assert.Equal(Page.Replace("<Grid", "<Grid T").Replace("<Page", "<Pages"), editor.Text);
            return Task.CompletedTask;
        }, preferences);
    });

    private static void Type(EditorSurface editor, string text) => editor.Document.Insert(editor.CaretOffset, text);
}
