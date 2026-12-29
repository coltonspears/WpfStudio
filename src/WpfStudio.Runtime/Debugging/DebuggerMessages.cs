namespace WpfStudio.Runtime.Debugging;

/// <summary>The debugged program paused or resumed. Sent on the UI thread.</summary>
public sealed record DebuggerStateMessage(bool IsStopped);
/// <summary>The debugger wants a source line shown: the selected frame, or a chosen breakpoint. Sent on the UI thread.</summary>
/// <param name="IsStop">The program is stopped there, so the line is marked as the one it goes on from.</param>
public sealed record DebuggerSourceMessage(string Path, int Line, bool IsStop);
/// <summary>The debugger wants a breakpoint's settings edited: its condition, hit count and log message. Sent on the UI thread.</summary>
public sealed record EditBreakpointMessage(BreakpointViewModel Breakpoint);
/// <summary>A value or an expression is to be put on the clipboard. Sent on the UI thread.</summary>
public sealed record DebuggerCopyMessage(string Text);
