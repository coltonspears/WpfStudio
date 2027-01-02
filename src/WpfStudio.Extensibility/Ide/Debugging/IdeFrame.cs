namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// A call on the stack of the paused thread.
/// </summary>
/// <param name="Function">The method.</param>
/// <param name="Path">Its file, or null for code without source.</param>
/// <param name="Line">The line that it is at, from 1.</param>
public sealed record IdeFrame(string Function, string? Path, int Line);
