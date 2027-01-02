namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// A long job of an extension that shows in the status bar. Disposing it ends the display.
/// </summary>
public interface IIdeProgress : IDisposable
{
    /// <summary>
    /// Says how far the job is.
    /// </summary>
    /// <param name="text">What is being done now.</param>
    /// <param name="fraction">How much is done, from 0 to 1, or null when that isn't known.</param>
    void Report(string text, double? fraction);
}
