namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// Shows how far something is.
/// </summary>
internal interface IProgressView : IDisposable
{
    void Report(string text, int? percent);
}
