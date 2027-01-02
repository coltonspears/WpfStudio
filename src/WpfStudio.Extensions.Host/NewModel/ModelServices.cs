using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Extensibility.Hosting;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// What WpfStudio does for extensions of the newer model.
/// </summary>
/// <param name="shell">Shows dialogs and windows.</param>
/// <param name="output">The Output pane.</param>
/// <param name="documents">The open files.</param>
/// <param name="editor">The editors.</param>
/// <param name="broker">The services that extensions offer to each other.</param>
internal sealed class ModelServices(
    IShellServices shell,
    IOutputServices output,
    IDocumentServices documents,
    IEditorServices editor,
    IServiceBroker broker) : IModelServices
{
    /// <inheritdoc/>
    public IShellServices Shell => shell;

    /// <inheritdoc/>
    public IOutputServices Output => output;

    /// <inheritdoc/>
    public IDocumentServices Documents => documents;

    /// <inheritdoc/>
    public IEditorServices Editor => editor;

    /// <inheritdoc/>
    public IServiceBroker Broker => broker;
}
