using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>The debugging commands that start from the editor or need the build: Run to cursor and Restart.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>
    /// Runs to the caret line. Paused or running, the session goes on to it; with no session, debugging starts and stops there.
    /// The line's breakpoint is the debugger's own: it is not listed, not saved, and goes at the next stop.
    /// </summary>
    [RelayCommand]
    private Task RunToCursorAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "Place the caret on a line of C# code to run to it";
            return;
        }
        if (await Debugger.RunToCursorAsync(document.State.Path, document.State.CaretLine)) return;
        if (!DebugCommand.CanExecute(null))
        {
            Debugger.CancelRunToCursor();
            Status = "Wait for the current workspace operation to finish";
            return;
        }
        try
        {
            await DebugCommand.ExecuteAsync(null);
        }
        finally
        {
            Debugger.CancelRunToCursor();
        } // Only a start that failed or was cancelled still has the line to forget.
    });

    /// <summary>Opens the Debugger pane's breakpoints at the function name box, filled with the name at the caret when there is one.</summary>
    [RelayCommand]
    private void BreakAtFunction()
    {
        if (ActiveDocument is { IsCSharp: true } document && document.DebugExpressionAt(document.State.CaretOffset) is { } name && !name.Contains('(')) Debugger.FunctionBreakpointName = name;
        Breakpoints.ShowCommand.Execute(null);
        Status = "Type a method name under Break at function, then press Enter";
    }

    /// <summary>
    /// Stops the program being debugged and starts it again the way Start debugging does: saving, building the startup
    /// project with the chosen configuration and launch profile, then launching. An attached process is left alone.
    /// </summary>
    [RelayCommand]
    private Task RestartDebuggingAsync() => GuardAsync(async () =>
    {
        if (!Debugger.IsActive)
        {
            Status = "Nothing is being debugged. Start debugging with F5.";
            return;
        }
        if (Debugger.CanDetach)
        {
            Status = "Restart starts programs again that WpfStudio started; this one was attached. Detach or stop it instead.";
            return;
        }
        Status = "Restarting…";
        await Debugger.StopCommand.ExecuteAsync(null);
        if (Debugger.IsActive)
        {
            Status = "The program could not be stopped, so it was not restarted";
            return;
        }
        await DebugCommand.ExecuteAsync(null);
    });
}
