using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Bookmarks: Ctrl+F2 toggles one on the caret line, F8 and Shift+F8 step through them, and the Task List lists them.
/// The shell keeps each open editor's marks in step with the list; they move with their lines as ShellViewModel.LineFollowing.cs says.
/// </summary>
public sealed partial class ShellViewModel
{
    private BookmarksViewModel? _bookmarks;

    /// <summary>The workspace's bookmarks, made on first use (the Task List pane asks for them when the window loads).</summary>
    public BookmarksViewModel Bookmarks
    {
        get
        {
            if (_bookmarks is not null) return _bookmarks;
            _bookmarks = new BookmarksViewModel(this, new WorkspaceStateStore<BookmarkItem>("bookmarks", _paths.DataDirectory), Messenger);
            _bookmarks.Changed += ShowBookmarksIn;
            _openTexts.Opened += state => ShowBookmarksIn(state.Path);
            foreach (var editor in Documents) ShowBookmarksIn(editor.State.Path);
            _bookmarks.LoadAsync().Forget(ReportBackgroundFault);
            return _bookmarks;
        }
    }

    [RelayCommand] private void ToggleBookmark()
    {
        if (ActiveDocument is not { } editor) { Status = "Open a file to bookmark a line in it"; return; }
        var state = editor.State;
        int line = LineOf(state.Content, state.CaretOffset);
        bool added = Bookmarks.Toggle(state.Path, line, LineAnchors.LineText(state.Content, line));
        Status = added ? $"Bookmarked line {line} of {state.Name} (F8 goes to the next bookmark)" : $"Removed the bookmark on line {line} of {state.Name}";
    }

    [RelayCommand] private Task NextBookmarkAsync() => GoToBookmarkAsync(forward: true);
    [RelayCommand] private Task PreviousBookmarkAsync() => GoToBookmarkAsync(forward: false);

    private Task GoToBookmarkAsync(bool forward) => GuardAsync(async () =>
    {
        var here = ActiveDocument is { } editor ? (editor.State.Path, LineOf(editor.State.Content, editor.State.CaretOffset)) : ((string, int)?)null;
        if (Bookmarks.Next(here, forward) is not { } next) { Status = "No bookmarks yet: Ctrl+F2 bookmarks the caret line"; return; }
        await Bookmarks.GoToAsync(next);
        if (Bookmarks.Items.Contains(next))
            Status = $"Bookmark {Bookmarks.Items.IndexOf(next) + 1} of {Bookmarks.Items.Count}: {next.Location}" + (next.HasLabel ? " · " + next.Label : "");
    });

    [RelayCommand] private void ClearBookmarks() => Bookmarks.ClearCommand.Execute(null);

    /// <summary>The Task List, on its Bookmarks tab.</summary>
    [RelayCommand] private void ShowBookmarks()
    {
        Bookmarks.PaneTab = 1;
        ToolRequested?.Invoke(Workbenches.TaskList);
    }

    private void ShowBookmarksIn(string path)
    {
        if (_bookmarks is null) return;
        foreach (var editor in Documents.Where(editor => editor.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            editor.BookmarkLines = _bookmarks.LinesFor(path);
    }

    /// <summary>The bookmark commands for the command palette and the shortcuts page.</summary>
    private IEnumerable<PaletteEntry> BookmarkCommands()
    {
        yield return Command("Edit", "Toggle bookmark", ToggleBookmarkCommand, shortcut: "Ctrl+F2", icon: "Pin", detail: "Bookmark the caret line, or remove its bookmark");
        yield return Command("Edit", "Next bookmark", NextBookmarkCommand, shortcut: "F8", icon: "ArrowDown");
        yield return Command("Edit", "Previous bookmark", PreviousBookmarkCommand, shortcut: "Shift+F8", icon: "ArrowUp");
        yield return Command("Edit", "Show bookmarks", ShowBookmarksCommand, icon: "List", detail: "In the Task List, where they can be labelled");
        yield return Command("Edit", "Clear all bookmarks", ClearBookmarksCommand, icon: "Trash");
    }
}
