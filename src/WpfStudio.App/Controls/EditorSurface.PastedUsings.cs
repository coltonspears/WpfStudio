using System.Windows;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls;

/// <summary>C# copied from one file and pasted in another brings the usings it needs.</summary>
public partial class EditorSurface
{
    // Longer than any code that is moved by hand; reading it would keep the worker from what is asked next.
    private const int LongestCopyRead = 200_000;

    /// <param name="Text">The code as it was copied, with plain line feeds.</param>
    /// <param name="Namespaces">What it needs, asked for as it is copied: cutting it takes it out of its file.</param>
    private sealed record CopiedCode(string Path, string Text, Task<IReadOnlyList<string>> Namespaces);

    private static CopiedCode? _copied;

    private void InitializePastedUsings()
    {
        // The editor's own HTML has the colours of the theme, pale on a white page, and is made of a whole file at once.
        DataObject.AddSettingDataHandler(TextArea, (_, e) =>
        {
            if (e.Format == DataFormats.Html) e.CancelCommand();
        });
        DataObject.AddCopyingHandler(TextArea, (_, e) =>
        {
            if (e.CommandCancelled) return;
            if (e.DataObject is DataObject data) AddColours(data);
            if (!e.IsDragDrop && e.DataObject.GetData(DataFormats.UnicodeText) is string text) RememberCopy(text);
        });
        DataObject.AddPastingHandler(TextArea, (_, e) =>
        {
            if (!e.CommandCancelled && e.DataObject.GetData(DataFormats.UnicodeText) is string text) FollowPaste(text);
        });
    }

    private void AddColours(DataObject data)
    {
        // Without a selection the caret's line is copied.
        IReadOnlyList<ISegment> copied = SelectionLength > 0 ? [.. TextArea.Selection.Segments] : [Document.GetLineByOffset(CaretOffset)];
        if (copied.Sum(segment => (long)segment.Length) is 0 or > LongestCopyRead) return;
        var highlighter = TextArea.TextView.GetService(typeof(IHighlighter)) as IHighlighter;
        HtmlClipboard.SetHtml(data, CopiedCodeHtml.Write(Document, highlighter, _semantic, copied, FontFamily, Options.IndentationSize));
    }

    private void RememberCopy(string text)
    {
        _copied = null;
        if (ViewModel is not { IsCSharp: true } vm || vm.Preferences?.AddUsingsOnPaste == false) return;
        // Without a selection the caret's line is copied.
        var line = Document.GetLineByOffset(CaretOffset);
        var (start, length) = SelectionLength > 0 ? (SelectionStart, SelectionLength) : (line.Offset, line.Length);
        if (length is 0 or > LongestCopyRead) return;
        _copied = new(vm.State.Path, PlainLines(text), vm.UsedNamespacesAsync(start, length));
    }

    private void FollowPaste(string text)
    {
        if (_copied is not { } copied || ViewModel is not { IsCSharp: true, IsReadOnly: false } vm || vm.Preferences?.AddUsingsOnPaste == false) return;
        if (copied.Path.Equals(vm.State.Path, StringComparison.OrdinalIgnoreCase) || PlainLines(text) != copied.Text) return;
        var place = Document.CreateAnchor(SelectionLength > 0 ? SelectionStart : CaretOffset);
        place.MovementType = AnchorMovementType.BeforeInsertion;
        place.SurviveDeletion = true;
        // The paste itself comes after this.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () => AddUsingsAsync(vm, copied, place).Forget(vm.ReportFault));
    }

    private async Task AddUsingsAsync(EditorViewModel vm, CopiedCode copied, TextAnchor place)
    {
        var needed = await copied.Namespaces;
        if (needed.Count == 0 || !ReferenceEquals(vm, _attached)) return;
        var missing = await vm.MissingUsingsAsync(place.Offset, needed);
        // Typing on meanwhile is fine: the directives go above, into the text as it is now.
        if (missing.Count == 0 || !ReferenceEquals(vm, _attached) || IsReadOnly) return;
        // An edit elsewhere ends typing at several carets, in the middle of a word perhaps, so it waits for that to be over.
        while (MultiCaretLayer.Of(this).Count > 1)
        {
            await Task.Delay(500);
            if (!ReferenceEquals(vm, _attached)) return;
        }
        var newLine = TextUtilities.GetNewLineFromDocument(Document, 1);
        using (Document.RunUpdate())
            foreach (var space in missing)
                if (UsingDirectives.Insertion(Text, space, newLine) is { } directive)
                    Document.Insert(directive.Offset, directive.Text);
        Report((missing.Count == 1 ? "Added using " + missing[0] : $"Added {missing.Count} usings: " + string.Join(", ", missing)) + " for the pasted code");
    }

    private static string PlainLines(string text) => text.ReplaceLineEndings("\n");
}
