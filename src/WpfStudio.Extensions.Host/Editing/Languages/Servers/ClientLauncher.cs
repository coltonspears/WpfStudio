using Microsoft.VisualStudio.LanguageServer.Client;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.Editing.Languages.Servers;

/// <summary>
/// Starts the server of an extension.
/// </summary>
/// <param name="client">The extension's part. It is only made when a file for it opens.</param>
/// <param name="contentTypes">The kinds of files that it is for.</param>
/// <param name="kinds">The kinds of files.</param>
/// <param name="files">The settings that extensions bring.</param>
internal sealed class ClientLauncher(Lazy<ILanguageClient> client, IReadOnlyList<string> contentTypes, TextKinds kinds, IExtensionFiles files) : IServerLauncher
{
    /// <inheritdoc/>
    public ServerDescription Description
    {
        get
        {
            var owner = Owners.Of(client.Value.GetType().Assembly) ?? "";
            var messages = client.Value as ILanguageClientCustomMessage2;

            return new ServerDescription(client.Value.Name ?? owner, owner)
            {
                // The extension has given the names as it wants them.
                Options = client.Value.InitializationOptions is { } options ? JToken.FromObject(options) : null,
                Sections = [.. client.Value.ConfigurationSections ?? []],
                SettingsFiles = files.SettingsOf(owner),
                WatchedFiles = [.. client.Value.FilesToWatch ?? []],
                Filter = messages?.MiddleLayer switch
                {
                    ILanguageClientMiddleLayer layer          => new MiddleLayer(layer.CanHandle, layer.HandleNotificationAsync, layer.HandleRequestAsync),
                    ILanguageClientMiddleLayer2<JToken> layer => new MiddleLayer(layer.CanHandle, layer.HandleNotificationAsync, layer.HandleRequestAsync),
                    _                                         => null
                },
                Target = messages?.CustomMessageTarget
            };
        }
    }

    /// <inheritdoc/>
    public string? LanguageOf(IIdeDocument document)
    {
        var kind = kinds.Of(document.Path);

        return contentTypes.Any(kind.IsOfType) ? kind.TypeName : null;
    }

    /// <inheritdoc/>
    public Task LoadAsync(IServerControl control)
    {
        client.Value.StartAsync += (_, _) => control.StartAsync();
        client.Value.StopAsync += (_, _) => control.StopAsync();

        return client.Value.OnLoadedAsync();
    }

    /// <inheritdoc/>
    public async Task<ServerStreams?> ActivateAsync(CancellationToken cancellationToken = default) =>
        await client.Value.ActivateAsync(cancellationToken) is { } connection ? new ServerStreams(connection.Reader, connection.Writer) : null;

    /// <inheritdoc/>
    public Task AttachAsync(JsonRpc rpc) => (client.Value as ILanguageClientCustomMessage2)?.AttachForCustomMessageAsync(rpc) ?? Task.CompletedTask;

    /// <inheritdoc/>
    public Task OnReadyAsync() => client.Value.OnServerInitializedAsync();

    /// <inheritdoc/>
    public async Task<string?> OnFailedAsync(Exception error)
    {
        var context = await client.Value.OnServerInitializeFailedAsync(new FailedStart(error));

        return client.Value.ShowNotificationOnInitializeFailed ? context?.FailureMessage : "";
    }
}
