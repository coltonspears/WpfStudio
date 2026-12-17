using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>The debugging commands that start from the editor or need the build: Run to cursor and Restart.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>
    /// Runs to the caret line. Paused or running, the session goes on to it; with no session, debugging starts and stops there.
    /// The line's breakpoint is the debugger's own: it is not listed, not saved, and goes at the next stop.
    /// </summary>
    [RelayCommand] private Task RunToCursorAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document) { Status = "Place the caret on a line of C# code to run to it"; return; }
        if (await Debugger.RunToCursorAsync(document.State.Path, document.State.CaretLine)) return;
        if (!DebugCommand.CanExecute(null)) { Debugger.CancelRunToCursor(); Status = "Wait for the current workspace operation to finish"; return; }
        try { await DebugCommand.ExecuteAsync(null); }
        finally { Debugger.CancelRunToCursor(); } // Only a start that failed or was cancelled still has the line to forget.
    });
}
