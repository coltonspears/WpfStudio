using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.App.Controls;

/// <summary>A statement is formatted as its ';' is typed, and a block as its '}' is.</summary>
public partial class EditorSurface
{
    /// <summary>Formats what the character before the caret has completed, as a step of its own to undo.</summary>
    internal void FormatTyped()
    {
        if (ViewModel is { IsCSharp: true, IsReadOnly: false } vm && vm.Preferences?.FormatWhileTyping != false) FormatTypedAsync(vm).Forget(vm.ReportFault);
    }

    private async Task FormatTypedAsync(EditorViewModel vm)
    {
        var typed = Document.Version;
        int end = CaretOffset;
        var edits = await vm.FormatTypedAsync(end);
        if (edits.Count == 0 || !ReferenceEquals(vm, _attached) || IsReadOnly || !typed.BelongsToSameDocumentAs(Document.Version)) return;
        // An edit elsewhere would end typing at several carets in the middle of a word.
        if (Editor.MultiCaretLayer.Of(this).Count > 1) return;
        // Typing on after it is fine. An edit before it, such as undoing it, is not: the changes were made for other text.
        if (typed.GetChangesTo(Document.Version).Any(change => change.Offset < end)) return;
        using (Document.RunUpdate())
        {
            foreach (var edit in edits.OrderByDescending(edit => edit.Start)) Document.Replace(edit.Start, edit.Length, edit.NewText);
        }
    }
}
