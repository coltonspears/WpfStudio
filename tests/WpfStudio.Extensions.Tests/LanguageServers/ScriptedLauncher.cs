using StreamJsonRpc;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// Starts a scripted server for files that end in ".script".
/// </summary>
/// <param name="server">The server.</param>
internal sealed class ScriptedLauncher(ScriptedServer server) : IServerLauncher
{
    /// <inheritdoc/>
    public ServerDescription Description { get; init; } = new("Script", "Sample.Extension");

    /// <summary>
    /// What starts and ends the server. Null until a file for it was opened.
    /// </summary>
    public IServerControl? Control { get; private set; }

    /// <summary>
    /// Whether it was told that the server is ready.
    /// </summary>
    public bool IsReady { get; private set; }

    /// <summary>
    /// Why the server can't start. Null when it can.
    /// </summary>
    public string? Trouble { get; set; }

    /// <inheritdoc/>
    public string? LanguageOf(IIdeDocument document) => document.Path.EndsWith(".script", StringComparison.Ordinal) ? "script" : null;

    /// <inheritdoc/>
    public Task LoadAsync(IServerControl control)
    {
        Control = control;

        return control.StartAsync();
    }

    /// <inheritdoc/>
    public Task<ServerStreams?> ActivateAsync(CancellationToken cancellationToken = default) =>
        Trouble is null ? Task.FromResult<ServerStreams?>(server.Start()) : throw new InvalidOperationException(Trouble);

    /// <inheritdoc/>
    public Task AttachAsync(JsonRpc rpc) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task OnReadyAsync()
    {
        IsReady = true;

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string?> OnFailedAsync(Exception error) => Task.FromResult<string?>(null);
}
