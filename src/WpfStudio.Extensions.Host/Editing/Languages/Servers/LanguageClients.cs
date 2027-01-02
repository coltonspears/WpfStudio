using System.ComponentModel.Composition;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.Editing.Languages.Servers;

/// <summary>
/// Makes the language servers of extensions known to WpfStudio.
/// </summary>
/// <param name="clients">What starts them.</param>
/// <param name="kinds">The kinds of files.</param>
/// <param name="servers">Runs servers.</param>
/// <param name="files">The settings that extensions bring.</param>
[Export]
[Export(typeof(ILanguageClientBroker))]
[method: ImportingConstructor]
internal sealed class LanguageClients(
    [ImportMany] IEnumerable<Lazy<ILanguageClient, IContentTypeMetadata>> clients,
    TextKinds kinds,
    ILanguageServers servers,
    IExtensionFiles files) : ILanguageClientBroker
{
    /// <summary>
    /// Makes those that are exported known.
    /// </summary>
    public void Begin()
    {
        foreach (var client in clients)
        {
            Add(client, client.Metadata.ContentTypes);
        }
    }

    /// <inheritdoc/>
    public Task LoadAsync(ILanguageClientMetadata metadata, ILanguageClient client)
    {
        Add(new Lazy<ILanguageClient>(client), metadata.ContentTypes);

        return Task.CompletedTask;
    }

    private void Add(Lazy<ILanguageClient> client, IEnumerable<string> contentTypes) => servers.Add(new ClientLauncher(client, [.. contentTypes], kinds, files));
}
