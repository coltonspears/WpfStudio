using Newtonsoft.Json.Linq;
using StreamJsonRpc;

namespace WpfStudio.LanguageServers.Connection;

/// <summary>
/// The connection to a server. What is told goes out in the order in which it was told.
/// </summary>
internal sealed class ServerConnection : IDisposable
{
    private readonly IMessageFilter? _filter;
    private Task _told = Task.CompletedTask;

    /// <summary>
    /// Connects.
    /// </summary>
    /// <param name="streams">How to talk to the server.</param>
    /// <param name="filter">What sees the messages on their way.</param>
    public ServerConnection(ServerStreams streams, IMessageFilter? filter)
    {
        _filter = filter;
        Rpc = new JsonRpc(new HeaderDelimitedMessageHandler(streams.Output, streams.Input, new JsonMessageFormatter()));
    }

    /// <summary>
    /// The connection itself.
    /// </summary>
    public JsonRpc Rpc { get; }

    /// <summary>
    /// Ends with the connection, and never fails.
    /// </summary>
    public Task Ended => EndAsync();

    /// <summary>
    /// Asks the server something.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says. Null for nothing.</param>
    /// <param name="cancellationToken">Takes the question back.</param>
    /// <returns>The answer. Null when the server has none.</returns>
    public async Task<JToken?> AskAsync(string method, object? parameters, CancellationToken cancellationToken = default)
    {
        await _told;
        if (parameters is null)
        {
            return await Rpc.InvokeWithCancellationAsync<JToken?>(method, [], cancellationToken);
        }

        var message = Json.Write(parameters);

        return _filter?.Handles(method) == true ? await _filter.AskAsync(method, message, SendAsync) : await SendAsync(message);

        Task<JToken?> SendAsync(JToken changed) => Rpc.InvokeWithParameterObjectAsync<JToken?>(method, changed, cancellationToken);
    }

    /// <summary>
    /// Tells the server something, without waiting until it is on its way.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    public void Tell(string method, object parameters) => _told = TellAfterAsync(_told, method, Json.Write(parameters));

    /// <summary>
    /// Waits until everything that was told is on its way.
    /// </summary>
    public Task FlushAsync() => _told;

    /// <inheritdoc/>
    public void Dispose() => Rpc.Dispose();

    private async Task TellAfterAsync(Task before, string method, JToken message)
    {
        await before;
        try
        {
            await (_filter?.Handles(method) == true ? _filter.TellAsync(method, message, SendAsync) : SendAsync(message));
        }
        catch (Exception error) when (error is ConnectionLostException or ObjectDisposedException or IOException)
        {
            // The server has gone, which Ended tells.
        }

        Task SendAsync(JToken changed) => Rpc.NotifyWithParameterObjectAsync(method, changed);
    }

    private async Task EndAsync()
    {
        try
        {
            await Rpc.Completion;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A server that crashes breaks the connection, which is an end as well.
        }
    }
}
