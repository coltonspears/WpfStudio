namespace Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;

/// <summary>
/// Whether a language server could be started.
/// </summary>
[Flags]
public enum ServerInitializationResult
{
    Succeeded = 1,
    Failed = 2
}
