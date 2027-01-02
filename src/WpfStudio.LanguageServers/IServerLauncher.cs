using StreamJsonRpc;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.LanguageServers;

/// <summary>
/// Starts a language server and hears what becomes of it.
/// </summary>
public interface IServerLauncher
{
    /// <summary>
    /// What is known about the server. It is read before each start.
    /// </summary>
    ServerDescription Description { get; }

    /// <summary>
    /// Names the language of a file as the server knows it.
    /// </summary>
    /// <param name="document">The file.</param>
    /// <returns>The name. Null when the file isn't for this server.</returns>
    string? LanguageOf(IIdeDocument document);

    /// <summary>
    /// The first file for the server has been opened.
    /// </summary>
    /// <param name="control">What starts and ends the server when its owner wants it.</param>
    Task LoadAsync(IServerControl control);

    /// <summary>
    /// Starts the server. It is called in the background.
    /// </summary>
    /// <param name="cancellationToken">Stops the start.</param>
    /// <returns>How to talk to it. Null when it doesn't want to run now.</returns>
    Task<ServerStreams?> ActivateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The connection is there, but nothing has been said yet.
    /// </summary>
    /// <param name="rpc">The connection.</param>
    Task AttachAsync(JsonRpc rpc);

    /// <summary>
    /// The server is ready.
    /// </summary>
    Task OnReadyAsync();

    /// <summary>
    /// The server couldn't start.
    /// </summary>
    /// <param name="error">Why.</param>
    /// <returns>What to tell the user. Null for the error's own message, and nothing to keep silent.</returns>
    Task<string?> OnFailedAsync(Exception error);
}
