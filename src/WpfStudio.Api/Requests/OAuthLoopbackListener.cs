using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace WpfStudio.Api.Requests;

/// <summary>
/// Hears the browser come back from an OAuth 2.0 sign-in (RFC 8252). It listens on 127.0.0.1 only, so nothing outside
/// this computer can reach it; it answers every request that is not the awaited one with an error and keeps waiting,
/// takes the one request for the redirect path that carries the expected <c>state</c>, and closes.
/// </summary>
internal sealed class OAuthLoopbackListener : IDisposable
{
    private const int MaxRequestBytes = 16 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private readonly TcpListener _listener;
    private readonly string _path;
    private bool _disposed;

    public OAuthLoopbackListener(string redirectUri)
    {
        var text = redirectUri.Trim();
        if (text.Length == 0) text = Models.OAuthDefaults.RedirectUri;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "http" || !(uri.Host == "127.0.0.1" || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new ApiRequestException($"'{text}' cannot be the redirect address. It must be an http address on 127.0.0.1 or localhost without a query, such as {Models.OAuthDefaults.RedirectUri}, and be registered with the authorization server.");
        // Port 80 is what a redirect address without a port parses to: any free port is used then, as desktop applications do.
        _listener = new TcpListener(IPAddress.Loopback, uri.IsDefaultPort ? 0 : uri.Port);
        try
        {
            _listener.Start();
        }
        catch (SocketException exception)
        {
            throw new ApiRequestException($"Port {uri.Port} on this computer cannot be listened on for the sign-in to come back to: {exception.Message} Close the program using it, or leave the port out of the redirect address to use any free one.", exception);
        }
        _path = uri.AbsolutePath;
        RedirectUri = new UriBuilder(uri) { Port = ((IPEndPoint)_listener.LocalEndpoint).Port }.Uri.AbsoluteUri;
        // "http://localhost" is registered without the slash a Uri adds, and servers compare redirect addresses as text.
        if (_path == "/" && !text.EndsWith('/')) RedirectUri = RedirectUri.TrimEnd('/');
    }

    /// <summary>The redirect address with the port in use: what the authorization server is told, and must be told again when the code is exchanged.</summary>
    public string RedirectUri { get; }

    /// <summary>The query of the request that came back with <paramref name="state"/>: <c>code</c>, or <c>error</c> and <c>error_description</c>.</summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(string state, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var completion = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepting = AcceptAsync(state, completion, deadline.Token);
        try
        {
            return await completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiRequestException($"No sign-in came back within {timeout.TotalMinutes:0.#} minutes. Choose Get new token to try again; if the browser showed an error about the redirect address, register {RedirectUri} with the authorization server.");
        }
        finally
        {
            deadline.Cancel();
            Dispose();
            await accepting.ConfigureAwait(false);
        }
    }

    private async Task AcceptAsync(string state, TaskCompletionSource<IReadOnlyDictionary<string, string>> completion, CancellationToken cancellationToken)
    {
        var serving = new List<Task>();
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                break;
            }
            // Each connection is served on its own: browsers open spare ones that send nothing for a while.
            serving.RemoveAll(task => task.IsCompleted);
            serving.Add(ServeAsync(client, state, completion, cancellationToken));
        }
        await Task.WhenAll(serving).ConfigureAwait(false);
    }

    private async Task ServeAsync(TcpClient client, string state, TaskCompletionSource<IReadOnlyDictionary<string, string>> completion, CancellationToken cancellationToken)
    {
        try
        {
            using (client)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(ReadTimeout);
                var stream = client.GetStream();
                var buffer = new byte[MaxRequestBytes];
                var length = 0;
                // The whole head is read, though only its first line is used: closing a socket with unread data resets the
                // connection, and the browser would show an error instead of the page.
                while (length < buffer.Length && buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    length += read;
                }
                if (buffer.AsSpan(0, length).IndexOf((byte)'\n') < 0) return;
                // Only the request line matters: "GET /callback?code=…&state=… HTTP/1.1".
                var line = Encoding.ASCII.GetString(buffer, 0, Math.Max(0, buffer.AsSpan(0, length).IndexOf((byte)'\n'))).TrimEnd('\r');
                var parts = line.Split(' ');
                if (parts.Length < 2 || parts[0] != "GET")
                {
                    await ReplyAsync(stream, "405 Method Not Allowed", "Nothing to see here.", timeout.Token).ConfigureAwait(false);
                    return;
                }
                var target = parts[1];
                var question = target.IndexOf('?', StringComparison.Ordinal);
                var path = question < 0 ? target : target[..question];
                if (!PathMatches(path))
                {
                    await ReplyAsync(stream, "404 Not Found", "Nothing to see here.", timeout.Token).ConfigureAwait(false);
                    return;
                }
                var query = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, value) in OAuthClient.ParseQuery(question < 0 ? "" : target[(question + 1)..])) query[name] = value;
                if (!query.TryGetValue("state", out var returned) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned), Encoding.UTF8.GetBytes(state)))
                {
                    await ReplyAsync(stream, "400 Bad Request", "This is not the sign-in WpfStudio is waiting for. Start again from the API client.", timeout.Token).ConfigureAwait(false);
                    return;
                }
                var refused = query.ContainsKey("error");
                await ReplyAsync(stream, "200 OK", refused ? "The sign-in was refused. Return to WpfStudio to see why." : "You are signed in. You can close this tab and return to WpfStudio.", timeout.Token).ConfigureAwait(false);
                completion.TrySetResult(query);
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private bool PathMatches(string path) => path == _path || _path == "/" && path.Length == 0 || path.TrimEnd('/') == _path.TrimEnd('/');

    // The text is fixed: nothing from the request is echoed into the page.
    private static async Task ReplyAsync(NetworkStream stream, string status, string message, CancellationToken cancellationToken)
    {
        var page = "<!doctype html><html><head><meta charset=\"utf-8\"><title>WpfStudio</title></head><body style=\"font-family:Segoe UI,sans-serif;margin:3em\"><h2>WpfStudio API client</h2><p>" + message + "</p></body></html>";
        var body = Encoding.UTF8.GetBytes(page);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _listener.Stop();
        _listener.Dispose();
    }
}
