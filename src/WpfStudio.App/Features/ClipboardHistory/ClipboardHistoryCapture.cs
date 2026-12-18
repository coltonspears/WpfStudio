using System.Windows;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text.ClipboardHistory;

namespace WpfStudio.App.Features.ClipboardHistory;

/// <summary>
/// Sees every Copy and Cut made in an editor without touching the editor: AvalonEdit raises
/// <see cref="DataObject.CopyingEvent"/> on its text area with the data it is about to put on the clipboard, and one class
/// handler for <see cref="TextArea"/>, registered once for the process, reads it. Nothing runs until a copy happens, and
/// text copied in other applications is never seen (there is no clipboard listener).
/// </summary>
internal static class ClipboardHistoryCapture
{
    /// <summary>The data format AvalonEdit adds to a whole-line copy made with nothing selected.</summary>
    internal const string WholeLineFormat = "MSDEVLineSelect";
    private static int _registered;

    /// <summary>Registers the class handler, the first time only, and returns an empty history for one shell.</summary>
    public static ClipboardHistoryStore Start()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            EventManager.RegisterClassHandler(typeof(TextArea), DataObject.CopyingEvent, new DataObjectCopyingEventHandler(OnCopying));
        return new();
    }

    private static void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        // A drag of the selection raises the same event; only Copy and Cut are remembered.
        if (e.CommandCancelled || e.IsDragDrop || sender is not TextArea area) return;
        // The shell of the window the editor is in. A floating document window's own data context is not the shell, but
        // the main window owns it.
        var window = Window.GetWindow(area);
        var shell = window?.DataContext as ShellViewModel ?? window?.Owner?.DataContext as ShellViewModel;
        if (shell is null || Read(area, e.DataObject, DateTimeOffset.Now) is not { } entry) return;
        shell.RecordEditorCopy(entry);
    }

    /// <summary>
    /// The copy as the history keeps it: its text, how it was taken (a selection, a whole line, a column) and the file it
    /// came from. Null when the data holds no text.
    /// </summary>
    internal static ClipboardHistoryEntry? Read(TextArea area, IDataObject data, DateTimeOffset now)
    {
        if (data.GetData(DataFormats.UnicodeText) is not string { Length: > 0 } text) return null;
        var shape = data.GetDataPresent(RectangleSelection.RectangularSelectionDataType) ? ClipboardHistoryShape.Rectangular
            : data.GetDataPresent(WholeLineFormat) ? ClipboardHistoryShape.WholeLine : ClipboardHistoryShape.Text;
        // TextEditor registers itself as a service of its text view, which works before the editor is shown.
        var surface = area.GetService(typeof(TextEditor)) as EditorSurface ?? Ancestor(area);
        return new(text, now, surface?.ViewModel?.State.Path, shape);
    }

    private static EditorSurface? Ancestor(DependencyObject element)
    {
        for (var current = System.Windows.Media.VisualTreeHelper.GetParent(element); current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
            if (current is EditorSurface surface) return surface;
        return null;
    }
}
