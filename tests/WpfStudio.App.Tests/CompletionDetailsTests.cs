using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;

namespace WpfStudio.App.Tests;

public sealed class CompletionDetailsTests
{
    [Fact]
    public Task TheCardOpensOnceTheSelectionRestsAndGoesWithTheList() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Sample.txt", "", async editor =>
    {
        var window = new CompletionWindow(editor.TextArea);
        Row[] rows = [new(editor, "First", "The first"), new(editor, "Second", "The second"), new(editor, "Bare", null)];
        foreach (var row in rows) window.CompletionList.CompletionData.Add(row);
        var details = new CompletionDetails(window);
        window.Show();
        window.CompletionList.SelectedItem = rows[0];
        WpfTest.Settle();
        // Nothing is built for an entry that is only passed.
        Assert.False(details.IsOpen);
        window.CompletionList.SelectedItem = rows[1];
        await EditorTest.UntilAsync(() => details.IsOpen);
        Assert.Equal(0, rows[0].Asked);
        Assert.Equal(1, rows[1].Asked);

        window.CompletionList.SelectedItem = rows[2];
        await EditorTest.UntilAsync(() => !details.IsOpen);
        window.CompletionList.SelectedItem = rows[0];
        await EditorTest.UntilAsync(() => details.IsOpen);
        window.Close();
        Assert.False(details.IsOpen);
    }));

    private sealed class Row(EditorSurface editor, string name, string? details) : CompletionRow(editor, name, null, [])
    {
        public int Asked { get; private set; }

        public override object? Details
        {
            get
            {
                Asked++;
                return details;
            }
        }

        public override void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
        }
    }
}
