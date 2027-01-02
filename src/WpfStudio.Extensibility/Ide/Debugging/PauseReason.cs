namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// Why the program that is debugged is paused.
/// </summary>
public enum PauseReason
{
    /// <summary>
    /// It reached a breakpoint.
    /// </summary>
    Breakpoint,

    /// <summary>
    /// A step is done.
    /// </summary>
    Step,

    /// <summary>
    /// The user paused it.
    /// </summary>
    User,

    /// <summary>
    /// It threw an exception.
    /// </summary>
    Exception
}
