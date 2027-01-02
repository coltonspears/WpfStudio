namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A button or link in an info bar.
/// </summary>
/// <param name="Text">Its text.</param>
/// <param name="RunAsync">What it does.</param>
public sealed record InfoBarAction(string Text, Func<Task> RunAsync);
