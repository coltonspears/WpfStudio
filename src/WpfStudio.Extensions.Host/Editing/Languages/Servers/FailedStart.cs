using Microsoft.VisualStudio.LanguageServer.Client;

namespace WpfStudio.Extensions.Host.Editing.Languages.Servers;

/// <summary>
/// Tells an extension that its server didn't start.
/// </summary>
/// <param name="error">Why.</param>
internal sealed class FailedStart(Exception error) : ILanguageClientInitializationInfo
{
    /// <inheritdoc/>
    public Exception InitializationException => error;

    /// <inheritdoc/>
    public bool IsInitialized => false;

    /// <inheritdoc/>
    public InitializationStatus Status => InitializationStatus.InitializationStarted;

    /// <inheritdoc/>
    public string StatusMessage => error.Message;
}
