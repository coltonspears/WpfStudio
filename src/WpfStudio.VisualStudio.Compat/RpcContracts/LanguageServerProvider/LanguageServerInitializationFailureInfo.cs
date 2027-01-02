namespace Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;

/// <summary>
/// Why a language server couldn't be started.
/// </summary>
public class LanguageServerInitializationFailureInfo
{
    public LanguageServerInitializationFailureInfo(Exception exception, string statusMessage)
    {
        Exception = exception;
        StatusMessage = statusMessage;
    }

    public Exception Exception { get; }

    public string StatusMessage { get; }
}
