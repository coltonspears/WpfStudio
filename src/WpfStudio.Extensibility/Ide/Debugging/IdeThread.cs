namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// A thread of the program that is debugged.
/// </summary>
/// <param name="Id">Its number.</param>
/// <param name="Name">Its name.</param>
public sealed record IdeThread(int Id, string Name);
