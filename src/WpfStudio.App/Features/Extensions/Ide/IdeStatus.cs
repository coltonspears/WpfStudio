using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The status bar for extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="dispatcher">Runs work on the UI thread.</param>
public sealed class IdeStatus(ShellViewModel shell, IUiDispatcher dispatcher) : IIdeStatus
{
    /// <inheritdoc/>
    public string Text
    {
        get => shell.Status;
        set => dispatcher.Post(() => shell.Status = value.Length == 0 ? "Ready" : value);
    }

    /// <inheritdoc/>
    public IIdeProgress Begin(string text)
    {
        var progress = new IdeProgress(this, dispatcher);
        progress.Report(text, null);

        return progress;
    }
}
