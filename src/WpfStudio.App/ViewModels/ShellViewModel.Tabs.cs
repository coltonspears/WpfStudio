using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// What the tab menu and the palette do with tabs: close them in bulk around pinned ones, pin them, reopen the ones closed last and
/// copy or reveal their paths. Also the places one was lately, for Recent locations. Commands take the tab whose menu was opened, or
/// act on the active one when given nothing.
/// </summary>
public sealed partial class ShellViewModel
{
    private readonly ClosedTabStack _closedTabs = new();
    private readonly RecentLocations _places = new();
    // The text each file had when its places were last moved, so an edit, even one made while it was not in front, moves them.
    private readonly Dictionary<string, string> _placeTexts = new(StringComparer.OrdinalIgnoreCase);
    private WorkspaceStateStore<string>? _pinStore;
    private HashSet<string> _pinned = new(StringComparer.OrdinalIgnoreCase);
    private string? _pinsFor;
    private Task _pinsLoaded = Task.CompletedTask;

    private WorkspaceStateStore<string> PinStore => _pinStore ??= new("pinned-tabs", _paths.DataDirectory);

    /// <summary>The tab a command acts on: the one given, or the active one when the command came from a menu or a shortcut.</summary>
    private EditorViewModel? TabFor(object? tab) => tab is null ? ActiveDocument : tab as EditorViewModel;

    private Task CloseTabsAsync(object? tab, TabCloseKind kind)
    {
        var target = TabFor(tab);
        if (tab is not null && target is null) return Task.CompletedTask;
        var closing = TabOrder.ToClose(Documents.ToArray(), target, kind, document => document.IsPinned, document => document.State.IsDirty);
        if (closing.Count == 0) { Status = Documents.Any(document => document.IsPinned) ? "Pinned tabs stay open; unpin a tab to close it this way" : "No tabs to close"; return Task.CompletedTask; }
        return CloseDocumentsAsync(closing);
    }

    [RelayCommand] private Task TogglePinTabAsync(object? tab) => GuardAsync(async () =>
    {
        if (TabFor(tab) is not { } document) return;
        await _pinsLoaded;
        document.IsPinned = !document.IsPinned;
        KeepPinnedFirst();
        Status = document.IsPinned ? $"Pinned {document.FileName}" : $"Unpinned {document.FileName}";
        await SavePinsAsync(except: null);
    });

    /// <summary>Opens the tab closed last again, where its caret and scroll were, pinned if it was.</summary>
    [RelayCommand] private Task ReopenClosedTabAsync() => GuardAsync(async () =>
    {
        var closed = _closedTabs.Pop(path => Documents.Any(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)), File.Exists);
        if (closed is null) { Status = "No closed tab to reopen"; return; }
        RecordNavigationOrigin();
        await OpenDocumentAsync(closed.Path);
        if (ActiveDocument is not { } document || !document.State.Path.Equals(closed.Path, StringComparison.OrdinalIgnoreCase)) return;
        document.Navigate(Math.Min(closed.CaretOffset, document.State.Content.Length));
        document.PendingScroll = closed.VerticalOffset;
        if (closed.WasPinned && !document.IsPinned) { document.IsPinned = true; KeepPinnedFirst(); await SavePinsAsync(except: null); }
    });

    [RelayCommand] private void CopyTabPath(object? tab)
    {
        if (TabFor(tab) is not { } document) return;
        Status = _clipboard.TrySetText(document.State.Path) ? "Full path copied" : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand] private void CopyTabRelativePath(object? tab)
    {
        if (TabFor(tab) is not { } document) return;
        var root = WorkspaceRoot;
        // A file outside the solution's folder has no path relative to it worth copying; its full path is.
        var path = root.Length > 0 && Path.GetRelativePath(root, document.State.Path) is var relative && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative)
            ? relative : document.State.Path;
        Status = _clipboard.TrySetText(path) ? "Relative path copied" : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand] private void RevealTab(object? tab)
    {
        if (TabFor(tab) is not { } document) return;
        if (!File.Exists(document.State.Path)) { Status = document.FileName + " is not saved on disk"; return; }
        _desktop.Reveal(document.State.Path);
    }

    private IEnumerable<PaletteEntry> TabCommands()
    {
        if (ActiveDocument is { } active)
            yield return Command("Window", active.IsPinned ? "Unpin tab" : "Pin tab", TogglePinTabCommand, icon: "Pin", detail: "A pinned tab stays first and stays open when tabs are closed together");
        yield return Command("Window", "Reopen closed tab", ReopenClosedTabCommand, shortcut: "Alt+Shift+T", icon: "Restart", detail: "Where its caret and scroll were");
        yield return Command("Window", "Copy full path of tab", CopyTabPathCommand, icon: "Copy");
        yield return Command("Window", "Copy relative path of tab", CopyTabRelativePathCommand, icon: "Copy", detail: "Relative to the solution's folder");
        yield return Command("Window", "Open containing folder of tab", RevealTabCommand, icon: "FolderOpen");
    }

    /// <summary>Keeps pinned tabs before the others in <see cref="Documents"/>; the dock reorders its tabs to match.</summary>
    private void KeepPinnedFirst()
    {
        var ordered = TabOrder.PinnedFirst(Documents, document => document.IsPinned);
        for (int i = 0; i < ordered.Count; i++)
        {
            int from = Documents.IndexOf(ordered[i]);
            if (from != i) Documents.Move(from, i);
        }
    }

    /// <summary>Pins are kept for each solution in the WpfStudio profile, and come back when its files are opened again.</summary>
    private void EnsurePinsLoaded()
    {
        var workspace = Workspace?.Path;
        if (string.Equals(workspace, _pinsFor, StringComparison.OrdinalIgnoreCase)) return;
        _pinsFor = workspace;
        _pinned = new(StringComparer.OrdinalIgnoreCase);
        // Another solution's closed tabs and places are not ways back into this one.
        _closedTabs.Clear(); _places.Clear(); _placeTexts.Clear();
        if (workspace is null) return;
        _pinsLoaded = LoadPinsAsync(workspace);
        _pinsLoaded.Forget(ReportBackgroundFault);
    }

    private async Task LoadPinsAsync(string workspace)
    {
        var pins = await PinStore.LoadAsync(workspace, _lifetime.Token);
        if (!string.Equals(workspace, _pinsFor, StringComparison.OrdinalIgnoreCase)) return;
        _pinned = new(pins, StringComparer.OrdinalIgnoreCase);
        bool any = false;
        foreach (var document in Documents.Where(document => _pinned.Contains(document.State.Path))) { document.IsPinned = true; any = true; }
        if (any) KeepPinnedFirst();
    }

    private Task SavePinsAsync(EditorViewModel? except)
    {
        if (Workspace?.Path is not { } workspace) return Task.CompletedTask;
        _pinned = new(Documents.Where(document => document.IsPinned && !ReferenceEquals(document, except)).Select(document => document.State.Path), StringComparer.OrdinalIgnoreCase);
        return PinStore.SaveAsync(workspace, _pinned.ToArray(), _lifetime.Token);
    }

    void IDocumentSessionHost.DocumentOpened(EditorViewModel editor)
    {
        ConnectNavigation(editor);
        ConnectMemberRefactorings(editor);
        EnsurePinsLoaded();
        _placeTexts[editor.State.Path] = editor.State.Content;
        if (_pinned.Contains(editor.State.Path)) { editor.IsPinned = true; KeepPinnedFirst(); }
    }

    void IDocumentSessionHost.DocumentClosing(EditorViewModel editor)
    {
        var state = editor.State;
        _closedTabs.Push(new(state.Path, state.CaretOffset, editor.ScrollOffset, editor.IsPinned));
        // A closed file's places keep the text they were in, for their code in Recent locations; a file with none needs nothing kept.
        if (!_places.Items.Any(place => place.Path.Equals(state.Path, StringComparison.OrdinalIgnoreCase))) _placeTexts.Remove(state.Path);
        if (editor.IsPinned) SavePinsAsync(except: editor).Forget(ReportBackgroundFault);
    }

    // ------------------------------------------------------------------ Recent locations
    /// <summary>Lists the places edited or jumped from lately, across files, each with its code.</summary>
    [RelayCommand] private void ShowRecentLocations() => Palette.OpenLocations();

    /// <summary>Remembers the caret as a place one was, before a jump takes it elsewhere.</summary>
    private void RecordJumpPlace()
    {
        if (ActiveDocument is not { } document) return;
        RememberPlaceText(document.State);
        _places.Record(document.State.Path, document.State.CaretOffset, document.State.Content, isEdit: false);
    }

    /// <summary>Remembers where the text was just edited, after moving the places the edit moved.</summary>
    private void RecordEditPlace(DocumentState state)
    {
        RememberPlaceText(state);
        _places.Record(state.Path, state.CaretOffset, state.Content, isEdit: true);
    }

    private void RememberPlaceText(DocumentState state)
    {
        if (_placeTexts.TryGetValue(state.Path, out var before) && !ReferenceEquals(before, state.Content)) _places.Shift(state.Path, TextChange.Between(before, state.Content));
        _placeTexts[state.Path] = state.Content;
    }

    IReadOnlyList<PaletteEntry> ICommandPaletteHost.RecentLocationEntries()
    {
        var entries = new List<PaletteEntry>();
        var root = WorkspaceRoot;
        foreach (var place in _places.Items)
        {
            // An open file's text is its buffer; a closed one's is the text it had when it closed, which is enough for two lines.
            var text = _store.Find(place.Path)?.Content ?? _placeTexts.GetValueOrDefault(place.Path);
            if (text is null && !File.Exists(place.Path)) continue;
            int offset = text is null ? 0 : Math.Min(place.Offset, text.Length);
            int line = text is null ? 1 : LocationLine(text, offset);
            var target = new NavigationLocation(place.Path, offset, line);
            entries.Add(new PaletteEntry($"{Path.GetFileName(place.Path)}:{line}", RelatedFileLocator.RelativeDirectory(place.Path, root),
                async () => { RecordNavigationOrigin(); await ReplayLocationAsync(target); }, place.IsEdit ? "Edited" : "Visited",
                IconKind: FileIconKindConverter.KindFor(place.Path), Preview: text is null ? "" : TwoLines(text, offset)));
        }
        return entries;
    }

    private static int LocationLine(string text, int offset)
    {
        int line = 1;
        for (int i = text.IndexOf('\n'); i >= 0 && i < offset; i = text.IndexOf('\n', i + 1)) line++;
        return line;
    }

    /// <summary>The place's line and the one after it, without their indentation, each cut to a readable length.</summary>
    private static string TwoLines(string text, int offset)
    {
        const int Longest = 120;
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var lines = new List<string>(2);
        for (int at = start; lines.Count < 2 && at <= text.Length; )
        {
            int end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            var line = text.AsSpan(at, end - at).Trim();
            if (line.Length > 0 || lines.Count > 0) lines.Add(line.Length > Longest ? string.Concat(line[..Longest], "…") : line.ToString());
            if (end == text.Length) break;
            at = end + 1;
        }
        return string.Join("\n", lines);
    }
}
