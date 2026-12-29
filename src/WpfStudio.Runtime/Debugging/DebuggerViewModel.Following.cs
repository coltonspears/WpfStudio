using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.Runtime.Debugging;

/// <summary>Breakpoints stay with their statements while the text around them is edited, and with their files when those move.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>How long edits pause before the moved breakpoints are written: typing above one moves it with every new line.</summary>
    internal TimeSpan FollowingSaveDelay { get; init; } = TimeSpan.FromMilliseconds(600);

    private int followingSaves;

    /// <summary>An open file's text changed from <paramref name="before"/> to <paramref name="after"/>. True when a breakpoint moved with it.</summary>
    public bool FollowEdit(string path, string before, string after)
    {
        var moves = store.Follow(path, before, after, IsActive);
        if (moves == BreakpointMoves.None) return false;
        SaveFollowedAsync(path, moves.HasFlag(BreakpointMoves.Joined)).Forget(fault => Error = fault.Message);
        return true;
    }

    /// <summary>Files were renamed or moved, and their breakpoints with them. True when there were any.</summary>
    public bool FollowMoves(IReadOnlyList<FileMove> moves)
    {
        if (!store.FollowMoves(moves)) return false;
        GuardAsync(store.SaveAsync).Forget(fault => Error = fault.Message);
        return true;
    }

    private async Task SaveFollowedAsync(string path, bool joined)
    {
        int turn = ++followingSaves;
        // The running program would still stop at the one that is gone.
        if (joined && IsActive) await GuardAsync(() => ApplyFileBreakpointsAsync(path));
        await Task.Delay(FollowingSaveDelay);
        if (turn == followingSaves) await GuardAsync(store.SaveAsync);
    }
}
