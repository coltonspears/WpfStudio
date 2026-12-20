using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.ClipboardHistory;
using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.App.Features.ClipboardHistory;

/// <summary>What the clipboard history picker needs from the shell.</summary>
public interface IClipboardHistoryHost
{
    /// <summary>The editor a paste goes into: the active document when it can be edited, else null.</summary>
    EditorViewModel? PasteTarget { get; }
    void ReportStatus(string status);
    /// <summary>The picker opened or closed.</summary>
    void ClipboardHistoryOpenChanged();
}

/// <summary>One entry as the picker lists it.</summary>
public sealed class ClipboardHistoryRow(ClipboardHistoryEntry entry, int number, DateTimeOffset now)
{
    public ClipboardHistoryEntry Entry { get; } = entry;
    /// <summary>1 to 9 for the entries a number key pastes; 0 for the rest.</summary>
    public int Number { get; } = number;
    public string NumberLabel => Number is > 0 and < 10 ? Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    public string FirstLine { get; } = ClipboardHistorySummary.FirstLine(entry.Text);
    public string Size { get; } = ClipboardHistorySummary.Size(entry.Text);
    public string Ago { get; } = ClipboardHistorySummary.Ago(entry.Time, now);
    public string Source { get; } = ClipboardHistorySummary.Source(entry);
    public bool HasSource => Source.Length > 0;
    public string Shape { get; } = ClipboardHistorySummary.ShapeLabel(entry.Shape);
    public bool HasShape => Shape.Length > 0;
    /// <summary>"3 lines · 120 characters · 2 min ago · MainWindow.xaml", for screen readers and the tooltip.</summary>
    public string Details => string.Join(" · ", new[] { Size, Shape, Ago, Source }.Where(part => part.Length > 0));
}

/// <summary>
/// Edit › Paste from history (Ctrl+Shift+V): the copies made in WpfStudio's editors, newest first, with the system
/// clipboard's own text first when it is something else. Typing filters; Enter or a number key pastes into the active
/// editor as one undo step and puts the entry back on the clipboard; Delete forgets an entry.
/// </summary>
public sealed partial class ClipboardHistoryViewModel(IClipboardHistoryHost host, ClipboardHistoryStore store, IClipboardService clipboard, TimeProvider? time = null) : ObservableObject
{
    /// <summary>The preview shows at most this many characters of a long entry.</summary>
    public const int PreviewLimit = 20_000;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private IReadOnlyList<ClipboardHistoryEntry> _listed = [];

    public ObservableCollection<ClipboardHistoryRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(HasSelection))]
    public partial ClipboardHistoryRow? Selected { get; set; }

    /// <summary>The name of the file the paste goes into, which the title shows.</summary>
    [ObservableProperty]
    public partial string Target { get; set; } = "";

    public bool HasSelection => Selected is not null;
    public bool IsEmpty => Rows.Count == 0;
    public string EmptyText => _listed.Count == 0 ? "Nothing copied yet. Copy or cut in an editor and it is listed here." : "No entry contains that text.";
    public string Preview => Selected?.Entry.Text is not { } text ? "" : text.Length <= PreviewLimit ? text : text[..PreviewLimit] + Environment.NewLine + "…";

    /// <summary>Opens the picker over the active editor. Nothing opens when no editor can take a paste.</summary>
    public bool Open()
    {
        if (host.PasteTarget is not { } editor)
        {
            host.ReportStatus("Open a file you can edit to paste from the clipboard history");
            return false;
        }
        Target = editor.State.Name;
        _listed = store.WithClipboard(clipboard.TryGetText(), _time.GetUtcNow());
        Filter = "";
        Refresh();
        IsOpen = true;
        return true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
        {
            Rows.Clear();
            _listed = [];
            Selected = null;
            OnPropertyChanged(nameof(IsEmpty));
        }
        host.ClipboardHistoryOpenChanged();
    }

    partial void OnFilterChanged(string value)
    {
        if (IsOpen) Refresh();
    }

    private void Refresh()
    {
        var now = _time.GetUtcNow();
        Rows.Clear();
        var number = 0;
        foreach (var entry in _listed.Where(entry => ClipboardHistorySummary.Matches(entry, Filter))) Rows.Add(new(entry, ++number, now));
        Selected = Rows.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int step)
    {
        if (Rows.Count == 0) return;
        var index = Selected is null ? -1 : Rows.IndexOf(Selected);
        Selected = Rows[Math.Clamp(index + step, 0, Rows.Count - 1)];
    }

    /// <summary>Enter: pastes the selected entry.</summary>
    [RelayCommand]
    private void Paste()
    {
        if (Selected is { } row) PasteRow(row);
    }

    /// <summary>A number key: pastes the entry with that number in the list as it is shown. False when there is none.</summary>
    public bool PasteNumber(int number)
    {
        if (number is < 1 or > 9 || number > Rows.Count) return false;
        PasteRow(Rows[number - 1]);
        return true;
    }

    /// <summary>Delete: forgets the selected entry and selects the one after it.</summary>
    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } row) return;
        var index = Rows.IndexOf(row);
        // The clipboard's own text is only shown, never kept; deleting it takes it off the list for now.
        store.Remove(row.Entry);
        _listed = [.. _listed.Where(entry => !ReferenceEquals(entry, row.Entry))];
        Refresh();
        if (Rows.Count > 0) Selected = Rows[Math.Clamp(index, 0, Rows.Count - 1)];
    }

    /// <summary>Clear history: forgets every entry. The system clipboard keeps what it holds.</summary>
    [RelayCommand]
    private void Clear()
    {
        store.Clear();
        _listed = [];
        Refresh();
        host.ReportStatus("Clipboard history cleared");
    }

    private void PasteRow(ClipboardHistoryRow row)
    {
        var entry = row.Entry;
        if (host.PasteTarget is not { } editor)
        {
            IsOpen = false;
            host.ReportStatus("Open a file you can edit to paste from the clipboard history");
            return;
        }
        var document = editor.State.Content;
        if (PasteAsInsertion.Paste(document, editor.SelectionStart, editor.SelectionLength, editor.State.CaretOffset, entry, editor.Indentation.Size) is not { } plan)
        {
            host.ReportStatus("A column copy pastes at the caret: clear the selection first");
            return;
        }
        IsOpen = false;
        ClipboardHistoryPaste.Apply(editor, plan);
        // As Visual Studio does, the pasted entry becomes what Ctrl+V pastes next, and the newest entry.
        var onClipboard = clipboard.TrySetText(entry.Text);
        store.MoveToFront(entry);
        host.ReportStatus(onClipboard ? $"Pasted {row.Size}" : $"Pasted {row.Size}. The clipboard is in use by another application, so Ctrl+V still pastes what it held.");
    }
}

/// <summary>Applies a paste to an editor as one undoable change, with nothing selected after it and the caret at its end.</summary>
internal static class ClipboardHistoryPaste
{
    public static void Apply(EditorViewModel editor, PasteAsPlan plan)
    {
        // The attached editor applies the edits as one change, so Ctrl+Z takes the paste back in one step. Without one
        // (a document not shown yet) the new text goes to the model, which the editor applies as one change when shown.
        if (editor.ApplyReplacements?.Invoke(plan.Edits) != true) editor.State.Content = plan.ApplyTo(editor.State.Content);
        var caret = Math.Clamp(plan.Caret, 0, editor.State.Content.Length);
        editor.RestoreSelection(caret, caret, 0);
        // Brings the caret into view and the keyboard back to the editor, also after a menu or the picker had it.
        editor.Navigate(caret);
    }
}
