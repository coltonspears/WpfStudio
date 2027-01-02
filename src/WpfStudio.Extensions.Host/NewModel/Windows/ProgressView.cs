using Microsoft.VisualStudio.Extensibility.Hosting;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.NewModel.Windows;

/// <summary>
/// Shows in the status bar how far something is.
/// </summary>
/// <param name="progress">The display there.</param>
internal sealed class ProgressView(IIdeProgress progress) : IProgressView
{
    /// <inheritdoc/>
    public void Report(string text, int? percent) => progress.Report(text, percent / 100.0);

    /// <inheritdoc/>
    public void Dispose() => progress.Dispose();
}
