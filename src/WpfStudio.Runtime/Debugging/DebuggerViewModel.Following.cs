using WpfStudio.Contracts;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Text;

namespace WpfStudio.Runtime.Debugging;

/// <summary>Breakpoints stay with their statements while the text around them is edited, and with their files when those move.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>How long edits pause before the moved breakpoints are written: typing above one moves it with every new line.</summary>
    internal TimeSpan FollowingSaveDelay { get; init; } = TimeSpan.FromMilliseconds(600);

    private int followingSaves;
    private bool isFollowingSaved = true;

    // How many are on their way to starting the program. Building it and launching it are one inside the other.
    private int starts;

    // Files edited since the program was built: the text it was built from, and the text now.
    private readonly Dictionary<string, (string Program, string Now)> programTexts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a line of the running program is in the text as it was edited since.</summary>
    public int TextLineOf(string path, int programLine) =>
        programTexts.TryGetValue(path, out var texts) ? LineAnchors.Follow(texts.Program, texts.Now, [programLine])[0] : programLine;

    /// <summary>Where the running program has a line of the text, which may have been edited since it was built.</summary>
    private int ProgramLineOf(string path, int line) =>
        programTexts.TryGetValue(path, out var texts) ? LineAnchors.Follow(texts.Now, texts.Program, [line])[0] : line;

    private void ForgetProgram()
    {
        programTexts.Clear();
        store.ForgetProgram();
    }

    /// <summary>
    /// The saved text is about to be built and debugged. An edit from now on is not in the program, so breakpoints it moves are
    /// still asked for where the program has them. Dispose this once the program runs, or will not.
    /// </summary>
    public IDisposable BeginProgram()
    {
        if (starts++ == 0 && !IsActive) ForgetProgram();
        return new ProgramStart(this);
    }

    private sealed class ProgramStart(DebuggerViewModel owner) : IDisposable
    {
        private bool isOver;

        public void Dispose()
        {
            if (isOver) return;
            isOver = true;
            if (--owner.starts == 0 && !owner.IsActive) owner.ForgetProgram();
        }
    }

    /// <summary>An open file's text changed from <paramref name="before"/> to <paramref name="after"/>. True when a breakpoint moved with it.</summary>
    public bool FollowEdit(string path, string before, string after)
    {
        bool isRunning = IsActive || starts > 0;
        if (isRunning) programTexts[path] = (programTexts.TryGetValue(path, out var texts) ? texts.Program : before, after);
        var moves = store.Follow(path, before, after, isRunning);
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

    /// <summary>Writes at once where edits moved breakpoints to, because the workspace or the window closes.</summary>
    public Task SaveFollowedNowAsync() => isFollowingSaved ? Task.CompletedTask : GuardAsync(SaveMovedAsync);

    private Task SaveMovedAsync()
    {
        followingSaves++;
        isFollowingSaved = true;
        return store.SaveAsync();
    }

    private async Task SaveFollowedAsync(string path, bool joined)
    {
        int turn = ++followingSaves;
        isFollowingSaved = false;
        // The running program would still stop at the one that is gone.
        if (joined && IsActive) await GuardAsync(() => ApplyFileBreakpointsAsync(path));
        await Task.Delay(FollowingSaveDelay);
        if (turn == followingSaves) await GuardAsync(SaveMovedAsync);
    }
}
