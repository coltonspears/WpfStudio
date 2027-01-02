using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The Output pane for extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="dispatcher">Runs work on the UI thread.</param>
/// <param name="messenger">Brings the pane to the front.</param>
public sealed class IdeOutput(ShellViewModel shell, IUiDispatcher dispatcher, IMessenger messenger) : IIdeOutput
{
    /// <inheritdoc/>
    public void Write(string name, string text) => dispatcher.Post(() => shell.OutputLogs.Write(text, name));

    /// <inheritdoc/>
    public void Clear(string name) => dispatcher.Post(() => shell.OutputLogs.Empty(name));

    /// <inheritdoc/>
    public void Show(string name) => dispatcher.Post(() =>
    {
        shell.OutputLogs.Select(name);
        messenger.Send(new ShowToolMessage(Workbenches.Output));
    });
}
