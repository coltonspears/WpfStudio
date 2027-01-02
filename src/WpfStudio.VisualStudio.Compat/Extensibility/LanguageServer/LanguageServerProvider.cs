using System.IO.Pipelines;
using Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;

namespace Microsoft.VisualStudio.Extensibility.LanguageServer;

/// <summary>
/// Starts a language server.
/// </summary>
public abstract class LanguageServerProvider : ExtensionPart
{
    /// <summary>
    /// The kind of file that those of language servers are based on. Microsoft Learn doesn't show the text: this is the one of the
    /// editor's own clients.
    /// </summary>
    public const string LanguageServerBaseDocumentType = "code-languageserver-base";

    protected LanguageServerProvider()
    {
    }

    protected LanguageServerProvider(ExtensionCore container, VisualStudioExtensibility extensibility)
        : base(container, extensibility)
    {
    }

    public bool Enabled
    {
        get;
        set
        {
            field = value;
            EnabledChanged?.Invoke();
        }
    }
    = true;

    /// <summary>
    /// What to do when the extension turns the server on or off.
    /// </summary>
    internal Action EnabledChanged { get; set; }

    /// <summary>
    /// What the server is told at its start.
    /// </summary>
    internal object InitializationOptions => LanguageServerOptions?.InitializationOptions;

    [CompileTimeEvaluation]
    public abstract LanguageServerProviderConfiguration LanguageServerProviderConfiguration { get; }

    protected LanguageServerOptions LanguageServerOptions { get; set; } = new();

    public abstract Task<IDuplexPipe> CreateServerConnectionAsync(CancellationToken cancellationToken);

    public virtual Task OnServerInitializationResultAsync(
        ServerInitializationResult serverInitializationResult,
        LanguageServerInitializationFailureInfo initializationFailureInfo,
        CancellationToken cancellationToken) => Task.CompletedTask;
}
