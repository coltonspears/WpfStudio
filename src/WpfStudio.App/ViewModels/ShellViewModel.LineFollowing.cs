using WpfStudio.App.Features.Documents;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>Bookmarks and breakpoints stay with their lines as the text of an open file changes, and with their files when those move.</summary>
public sealed partial class ShellViewModel
{
    private readonly OpenTextFollower _openTexts = new();

    private void InitializeLineFollowing()
    {
        _openTexts.Changed += FollowLines;
        Documents.CollectionChanged += (_, _) => _openTexts.Update(Documents.Select(editor => editor.State));
    }

    /// <summary>The window closes without the edits in these documents: what moved with them goes back to where it is in the saved text.</summary>
    private async Task SaveFollowedLinesAsync(IReadOnlyCollection<EditorViewModel> discarded)
    {
        _openTexts.Update(Documents.Except(discarded).Select(editor => editor.State));
        await Debugger.SaveFollowedNowAsync();
        if (_bookmarks is not null) await _bookmarks.SaveNowAsync();
    }

    private void FollowLines(DocumentState state, string before, string after)
    {
        _bookmarks?.Follow(state.Path, before, after);
        if (Debugger.FollowEdit(state.Path, before, after)) Breakpoints.RefreshMarkers();
        if (Documents.FirstOrDefault(editor => ReferenceEquals(editor.State, state)) is { ExecutionLine: > 0 } stopped)
            stopped.ExecutionLine = LineAnchors.Follow(before, after, [stopped.ExecutionLine])[0];
    }

    private void FollowFileMoves(IReadOnlyList<FileMove> moves)
    {
        _bookmarks?.FollowMoves(moves);
        if (Debugger.FollowMoves(moves)) Breakpoints.RefreshMarkers();
    }
}
