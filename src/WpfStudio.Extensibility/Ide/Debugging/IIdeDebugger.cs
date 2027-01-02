namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// The debugger of the window.
/// </summary>
public interface IIdeDebugger
{
    /// <summary>
    /// Whether a program is debugged.
    /// </summary>
    bool IsActive { get; }

    /// <summary>
    /// The process that is debugged. Null while there is none.
    /// </summary>
    int? ProcessId { get; }

    /// <summary>
    /// Why it is paused, or null while it runs or there is none.
    /// </summary>
    PauseReason? Pause { get; }

    /// <summary>
    /// All breakpoints in files.
    /// </summary>
    IReadOnlyList<IdeBreakpoint> Breakpoints { get; }

    /// <summary>
    /// The thread that is paused and shown, or null.
    /// </summary>
    IdeThread? Thread { get; }

    /// <summary>
    /// The calls of the paused thread, the newest first. Empty while the program runs.
    /// </summary>
    Task<IReadOnlyList<IdeFrame>> ReadStackAsync();

    /// <summary>
    /// The local variables of a call.
    /// </summary>
    /// <param name="frame">Its place in the stack, from 0.</param>
    Task<IReadOnlyList<IdeValue>> ReadLocalsAsync(int frame);

    /// <summary>
    /// The members of a value.
    /// </summary>
    /// <param name="reference">The value's reference.</param>
    Task<IReadOnlyList<IdeValue>> ReadMembersAsync(int reference);

    /// <summary>
    /// The value of an expression in the call that is shown.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The value, or null when it has none there.</returns>
    Task<IdeValue?> EvaluateAsync(string expression);

    /// <summary>
    /// Sets a breakpoint, or changes the one on that line.
    /// </summary>
    /// <param name="breakpoint">The breakpoint.</param>
    Task SetAsync(IdeBreakpoint breakpoint);

    /// <summary>
    /// Takes a breakpoint away.
    /// </summary>
    /// <param name="breakpoint">The breakpoint.</param>
    Task RemoveAsync(IdeBreakpoint breakpoint);

    /// <summary>
    /// Begins to debug a program that runs already.
    /// </summary>
    /// <param name="process">The process's number.</param>
    Task AttachAsync(int process);
}
