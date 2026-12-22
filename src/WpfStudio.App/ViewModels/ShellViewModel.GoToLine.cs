using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Go to line. The palette's ':' mode asks for the place and has the editor behind it show each line as its number is
/// typed. Accepting one records where the caret was before any of that, so Back returns there; closing the palette
/// puts the caret and selection back.
/// </summary>
public sealed partial class ShellViewModel
{
    // Where the caret and selection were when the first line was previewed.
    private (EditorViewModel Document, int Caret, int Start, int Length, int Line)? _lineOrigin;

    [RelayCommand]
    private void GoToLine()
    {
        if (ActiveDocument is null)
        {
            Status = "Open a file to go to a line in it";
            return;
        }
        Palette.OpenLine();
    }

    private static int LineOf(string text, int offset) => text.AsSpan(0, Math.Clamp(offset, 0, text.Length)).Count('\n') + 1;

    // Relative places count from where the caret was, not from the line a preview moved it to.
    (int Line, int Count)? ICommandPaletteHost.ActiveLines => ActiveDocument is not { } document ? null
        : (_lineOrigin is { } origin && ReferenceEquals(origin.Document, document) ? origin.Line : LineOf(document.State.Content, document.State.CaretOffset), LineTarget.CountLines(document.State.Content));

    void ICommandPaletteHost.PreviewLine(LineTarget target)
    {
        if (ActiveDocument is not { } document) return;
        var state = document.State;
        if (_lineOrigin is not { } origin || !ReferenceEquals(origin.Document, document))
            _lineOrigin = (document, state.CaretOffset, document.SelectionStart, document.SelectionLength, LineOf(state.Content, state.CaretOffset));
        int offset = target.OffsetIn(state.Content);
        // Moves the caret and scrolls it into view without taking the keyboard from the palette.
        document.RestoreSelection(offset, offset, 0);
    }

    void ICommandPaletteHost.EndLinePreview(bool accepted)
    {
        // An accepted place is gone to next, and that is what reads where the caret was.
        if (accepted || _lineOrigin is not { } origin) return;
        _lineOrigin = null;
        if (Documents.Contains(origin.Document)) origin.Document.RestoreSelection(origin.Caret, origin.Start, origin.Length);
    }

    Task ICommandPaletteHost.GoToLineAsync(LineTarget target)
    {
        var origin = _lineOrigin;
        _lineOrigin = null;
        if (ActiveDocument is not { } document) return Task.CompletedTask;
        var state = document.State;
        if (_historyReplays == 0)
            _history.Record(origin is { } from && ReferenceEquals(from.Document, document) ? new(state.Path, Math.Min(from.Caret, state.Content.Length), from.Line)
                : new(state.Path, state.CaretOffset, LineOf(state.Content, state.CaretOffset)));
        document.Navigate(target.OffsetIn(state.Content));
        Status = target.Clamped ? $"Line {target.Line} is the {(target.Line == 1 ? "first" : "last")} line of {document.FileName}" : $"Line {target.Line} of {document.FileName}";
        return Task.CompletedTask;
    }

    /// <summary>The commands of go to line, replace in files, bookmarks and callers, for the command palette and the shortcuts page.</summary>
    private IEnumerable<PaletteEntry> EditorEssentialCommands()
    {
        yield return Command("Edit", "Go to line…", GoToLineCommand, shortcut: "Ctrl+G", icon: "ArrowRight", detail: "A line, line:column, or +n and -n lines from the caret");
        yield return Command("Edit", "Replace in files…", ReplaceInFilesCommand, shortcut: "Ctrl+Shift+H", icon: "Swap", detail: "Find in workspace with a Replace row; every change is reviewed first");
        foreach (var entry in BookmarkCommands()) yield return entry;
        foreach (var entry in CallerCommands()) yield return entry;
    }
}
