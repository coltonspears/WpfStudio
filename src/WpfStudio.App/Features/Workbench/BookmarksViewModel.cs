using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Core;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Workbench;

/// <summary>A bookmark in the Task List: the place, the text of its line when last seen, and a label the user may give it.</summary>
public sealed partial class BookmarkEntry(string path, int line, string label) : ObservableObject
{
    public string Path { get; } = path;
    public string FileName => System.IO.Path.GetFileName(Path);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Location))] public partial int Line { get; set; } = line;
    [ObservableProperty] public partial string LineText { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLabel))] public partial string Label { get; set; } = label;
    public bool HasLabel => Label.Length > 0;
    public string Location => $"{FileName}:{Line}";
    public BookmarkItem ToItem() => new(Path, Line, Label.Trim());
}

/// <summary>
/// The workspace's bookmarks: places to come back to, toggled on the caret line, stepped through in file and line order,
/// kept per workspace, and listed in the Task List. Lines follow edits made in the editor; a bookmark whose file is gone
/// is dropped without a word.
/// </summary>
public sealed partial class BookmarksViewModel : ObservableObject, IDisposable
{
    private readonly IWorkbenchHost _host;
    private readonly WorkspaceStateStore<BookmarkItem> _store;
    private readonly IMessenger _messenger;
    private string? _loadedFor;
    private CancellationTokenSource? _pendingSave;
    private bool _loading;

    public BookmarksViewModel(IWorkbenchHost host, WorkspaceStateStore<BookmarkItem> store, IMessenger messenger)
    {
        _host = host; _store = store; _messenger = messenger;
        messenger.Register<BookmarksViewModel, WorkspaceChangedMessage>(this, static (bookmarks, _) => bookmarks.LoadAsync().Forget(bookmarks.Report));
    }

    /// <summary>In file and line order.</summary>
    public ObservableCollection<BookmarkEntry> Items { get; } = [];
    [ObservableProperty] public partial BookmarkEntry? Selected { get; set; }
    /// <summary>The Task List pane's tab: 0 for comments, 1 for bookmarks.</summary>
    [ObservableProperty] public partial int PaneTab { get; set; }
    public bool HasItems => Items.Count > 0;
    /// <summary>The files whose bookmarks changed; the editors of those files redraw their marks.</summary>
    public event Action<string>? Changed;

    /// <summary>Replaces the bookmarks with the ones saved for the current workspace, dropping those whose file is gone.</summary>
    public async Task LoadAsync()
    {
        var workspace = _host.WorkspacePath;
        if (string.Equals(workspace, _loadedFor, StringComparison.OrdinalIgnoreCase)) return;
        _loadedFor = workspace;
        var previous = Items.Select(item => item.Path).ToArray();
        _loading = true;
        try
        {
            Items.Clear();
            if (workspace is not null)
            {
                var saved = await _store.LoadAsync(workspace, _host.Lifetime);
                if (!string.Equals(_host.WorkspacePath, workspace, StringComparison.OrdinalIgnoreCase)) return;
                var texts = _host.OpenDocumentTexts();
                var present = await Task.Run(() => saved.Where(item => texts.ContainsKey(item.Path) || File.Exists(item.Path)).ToArray(), _host.Lifetime);
                foreach (var item in present.DistinctBy(item => (item.Path.ToUpperInvariant(), item.Line)))
                    Insert(new BookmarkEntry(item.Path, Math.Max(1, item.Line), item.Label) { LineText = texts.TryGetValue(item.Path, out var text) ? LineAnchors.LineText(text, item.Line) : "" });
                if (present.Length != saved.Count) SaveSoon();
                // Lines of closed files are read in the background; the list shows the place meanwhile.
                FillLineTextsAsync(Items.Where(entry => entry.LineText.Length == 0).ToArray()).Forget(Report);
            }
        }
        finally { _loading = false; }
        foreach (var path in previous.Concat(Items.Select(item => item.Path)).Distinct(StringComparer.OrdinalIgnoreCase)) Changed?.Invoke(path);
        OnPropertyChanged(nameof(HasItems));
    }

    private async Task FillLineTextsAsync(IReadOnlyList<BookmarkEntry> entries)
    {
        foreach (var file in entries.GroupBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            string text;
            try { text = await SharedFile.ReadAllTextAsync(file.Key, _host.Lifetime); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in file) entry.LineText = LineAnchors.LineText(text, entry.Line);
        }
    }

    /// <summary>The bookmarked lines of a file, in order.</summary>
    public IReadOnlyList<int> LinesFor(string path) =>
        Items.Where(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Select(item => item.Line).Order().ToArray();

    /// <summary>Adds a bookmark on the line, or removes the one there. True when the line is now bookmarked.</summary>
    public bool Toggle(string path, int line, string lineText)
    {
        if (Find(path, line) is { } existing) { Items.Remove(existing); Touched(path); return false; }
        Insert(new BookmarkEntry(path, line, "") { LineText = lineText.Trim() });
        Touched(path);
        return true;
    }

    public BookmarkEntry? Find(string path, int line) => Items.FirstOrDefault(item => item.Line == line && item.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The bookmark after (or before) a place, in file and line order, going round at the end. A place without a file
    /// starts from the first (or last) bookmark.
    /// </summary>
    public BookmarkEntry? Next((string Path, int Line)? from, bool forward)
    {
        if (Items.Count == 0) return null;
        if (from is not { } place) return forward ? Items[0] : Items[^1];
        int Compare(BookmarkEntry item) { int byPath = string.Compare(item.Path, place.Path, StringComparison.OrdinalIgnoreCase); return byPath != 0 ? byPath : item.Line.CompareTo(place.Line); }
        return forward ? Items.FirstOrDefault(item => Compare(item) > 0) ?? Items[0] : Items.LastOrDefault(item => Compare(item) < 0) ?? Items[^1];
    }

    /// <summary>
    /// An open document's text changed from <paramref name="before"/> to <paramref name="after"/>: its bookmarks move with
    /// their lines, two that meet become one, and the shown line texts follow.
    /// </summary>
    public void Follow(string path, string before, string after)
    {
        var entries = Items.Where(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length == 0) return;
        var moved = LineAnchors.Follow(before, after, entries.Select(entry => entry.Line).ToArray());
        int lineCount = LineTarget.CountLines(after);
        bool changed = false;
        var kept = new HashSet<int>();
        for (int index = 0; index < entries.Length; index++)
        {
            int line = Math.Clamp(moved[index], 1, lineCount);
            if (!kept.Add(line)) { Items.Remove(entries[index]); changed = true; continue; }
            if (entries[index].Line != line) { entries[index].Line = line; changed = true; }
        }
        foreach (var entry in entries.Where(entry => Items.Contains(entry))) entry.LineText = LineAnchors.LineText(after, entry.Line);
        if (!changed) return;
        Resort();
        Touched(path);
    }

    /// <summary>Files were renamed or moved: their bookmarks go with them.</summary>
    public void FollowMoves(IReadOnlyList<FileMove> moves)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Items.ToArray())
        {
            if (FileMoves.Follow(entry.Path, moves) is not { } target) continue;
            Items.Remove(entry);
            Insert(new BookmarkEntry(target, entry.Line, entry.Label) { LineText = entry.LineText });
            paths.Add(target);
        }
        foreach (var path in paths) Touched(path);
    }

    [RelayCommand] private Task NavigateAsync(BookmarkEntry? entry) => entry is null ? Task.CompletedTask : _host.GuardAsync(() => GoToAsync(entry));

    /// <summary>Goes to a bookmark; one whose file is gone is dropped instead.</summary>
    public async Task GoToAsync(BookmarkEntry entry)
    {
        if (!File.Exists(entry.Path) && !_host.OpenDocumentPaths.Contains(entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            Items.Remove(entry); Touched(entry.Path);
            _host.ReportStatus($"{entry.FileName} no longer exists; its bookmark was removed");
            return;
        }
        await _host.NavigateAsync(entry.Path, entry.Line, 1);
    }

    [RelayCommand] private void Remove(BookmarkEntry? entry)
    {
        if (entry is null || !Items.Remove(entry)) return;
        Touched(entry.Path);
    }

    [RelayCommand] private void Clear()
    {
        if (Items.Count == 0) return;
        var paths = Items.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Items.Clear();
        foreach (var path in paths) Changed?.Invoke(path);
        OnPropertyChanged(nameof(HasItems));
        SaveSoon();
        _host.ReportStatus("Removed every bookmark");
    }

    private void Insert(BookmarkEntry entry)
    {
        int index = 0;
        while (index < Items.Count && Order(Items[index], entry) < 0) index++;
        Items.Insert(index, entry);
        entry.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(BookmarkEntry.Label) && !_loading) SaveSoon(); };
    }

    private static int Order(BookmarkEntry first, BookmarkEntry second)
    {
        int byPath = string.Compare(first.Path, second.Path, StringComparison.OrdinalIgnoreCase);
        return byPath != 0 ? byPath : first.Line.CompareTo(second.Line);
    }

    private void Resort()
    {
        var ordered = Items.Order(Comparer<BookmarkEntry>.Create(Order)).ToArray();
        for (int index = 0; index < ordered.Length; index++)
        {
            int current = Items.IndexOf(ordered[index]);
            if (current != index) Items.Move(current, index);
        }
    }

    private void Touched(string path)
    {
        Changed?.Invoke(path);
        OnPropertyChanged(nameof(HasItems));
        SaveSoon();
    }

    private (string Workspace, IReadOnlyList<BookmarkItem> Items)? _unsaved;

    /// <summary>Saves a moment after the last change, so typing in a bookmarked file does not write on every keystroke.</summary>
    private void SaveSoon()
    {
        if (_loading || _loadedFor is not { } workspace) return;
        _pendingSave?.Cancel(); _pendingSave?.Dispose();
        var pending = _pendingSave = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        var items = Items.Select(item => item.ToItem()).ToArray();
        _unsaved = (workspace, items);
        SaveAfterAsync(TimeSpan.FromMilliseconds(600), pending.Token).Forget(Report);
    }

    /// <summary>Saves at once what would be saved in a moment, because the window closes.</summary>
    public Task SaveNowAsync()
    {
        _pendingSave?.Cancel();
        return SaveAfterAsync(TimeSpan.Zero, CancellationToken.None);
    }

    private async Task SaveAfterAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            if (_unsaved is not { } unsaved) return;
            _unsaved = null;
            await _store.SaveAsync(unsaved.Workspace, unsaved.Items, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { _host.ReportStatus("Bookmarks could not be saved: " + exception.Message); }
    }

    private void Report(Exception fault) { if (fault is not OperationCanceledException) _host.ReportStatus("Bookmarks: " + fault.Message); }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        _pendingSave?.Cancel(); _pendingSave?.Dispose(); _pendingSave = null;
    }
}
