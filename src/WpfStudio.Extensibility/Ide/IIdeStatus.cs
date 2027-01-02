namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The status bar, as extensions use it. Every member can be called from any thread.
/// </summary>
public interface IIdeStatus
{
    /// <summary>
    /// The text in the status bar.
    /// </summary>
    string Text { get; set; }

    /// <summary>
    /// Shows that a long job runs.
    /// </summary>
    /// <param name="text">What is being done.</param>
    /// <returns>The job. Disposing it ends the display.</returns>
    IIdeProgress Begin(string text);
}
