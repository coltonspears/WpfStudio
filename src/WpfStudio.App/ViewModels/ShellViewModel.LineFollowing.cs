using WpfStudio.App.Features.Documents;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;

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

    private void FollowLines(DocumentState state, string before, string after)
    {
        _bookmarks?.Follow(state.Path, before, after);
        if (Debugger.FollowEdit(state.Path, before, after)) Breakpoints.RefreshMarkers();
    }

    private void FollowFileMoves(IReadOnlyList<FileMove> moves)
    {
        _bookmarks?.FollowMoves(moves);
        if (Debugger.FollowMoves(moves)) Breakpoints.RefreshMarkers();
    }
}
