using System.Globalization;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// A long job of an extension in the status bar.
/// </summary>
/// <param name="status">The status bar.</param>
/// <param name="dispatcher">Runs things on the thread of the window.</param>
internal sealed class IdeProgress(IIdeStatus status, IUiDispatcher dispatcher) : IIdeProgress
{
    private string _shown = "";

    /// <inheritdoc/>
    public void Report(string text, double? fraction)
    {
        _shown = fraction is { } done
            ? string.Create(CultureInfo.CurrentCulture, $"{text} ({done:P0})")
            : text;
        status.Text = _shown;
    }

    /// <inheritdoc/>
    public void Dispose() => dispatcher.Post(() =>
    {
        // The last report may still be on its way until now, or something newer may stand there.
        if (status.Text == _shown)
        {
            status.Text = "";
        }
    });
}
