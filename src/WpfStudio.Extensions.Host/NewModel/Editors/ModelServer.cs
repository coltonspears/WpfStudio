using Microsoft.VisualStudio.Extensibility.LanguageServer;
using Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;
using StreamJsonRpc;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Content;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Starts the language server of an extension of the newer model.
/// </summary>
/// <param name="provider">The extension's object.</param>
/// <param name="owner">The id of the extension.</param>
/// <param name="texts">Its texts.</param>
/// <param name="kinds">The kinds of files.</param>
/// <param name="files">The files without code that extensions bring.</param>
internal sealed class ModelServer(LanguageServerProvider provider, string owner, ModelTexts texts, DocumentKinds kinds, IExtensionFiles files) : IServerLauncher
{
    /// <inheritdoc/>
    public ServerDescription Description => new(texts.Of(provider.LanguageServerProviderConfiguration.DisplayName), owner)
    {
        Options = provider.InitializationOptions,
        SettingsFiles = files.SettingsOf(owner)
    };

    /// <inheritdoc/>
    public string? LanguageOf(IIdeDocument document) =>
        kinds.Fits(document.Path, provider.LanguageServerProviderConfiguration.AppliesTo) ? kinds.NameOf(document.Path) : null;

    /// <inheritdoc/>
    public Task LoadAsync(IServerControl control)
    {
        provider.EnabledChanged = () => _ = provider.Enabled ? control.StartAsync() : control.StopAsync();

        return provider.Enabled ? control.StartAsync() : Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task<ServerStreams?> ActivateAsync(CancellationToken cancellationToken = default)
    {
        if (!provider.Enabled || await provider.CreateServerConnectionAsync(cancellationToken) is not { } pipe)
        {
            return null;
        }

        return new ServerStreams(pipe.Input.AsStream(), pipe.Output.AsStream());
    }

    /// <inheritdoc/>
    public Task AttachAsync(JsonRpc rpc) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task OnReadyAsync() => provider.OnServerInitializationResultAsync(ServerInitializationResult.Succeeded, null, CancellationToken.None);

    /// <inheritdoc/>
    public async Task<string?> OnFailedAsync(Exception error)
    {
        await provider.OnServerInitializationResultAsync(ServerInitializationResult.Failed, new LanguageServerInitializationFailureInfo(error, error.Message), CancellationToken.None);

        return null;
    }
}
