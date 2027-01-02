using System.ComponentModel.Composition;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;
using WpfStudio.Extensions.Tests.LanguageServers;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Starts a scripted server as an extension for Visual Studio does, and writes all texts that the server tells in capitals.
/// </summary>
[Export]
[Export(typeof(ILanguageClient))]
[ContentType("script")]
internal sealed class ScriptClient : ILanguageClient, ILanguageClientCustomMessage2, ILanguageClientMiddleLayer
{
    /// <inheritdoc/>
    public event AsyncEventHandler<EventArgs>? StartAsync;

    /// <inheritdoc/>
    public event AsyncEventHandler<EventArgs>? StopAsync;

    /// <summary>
    /// The server.
    /// </summary>
    public ScriptedServer Server { get; } = new() { Abilities = """{ "textDocumentSync": 2, "hoverProvider": true }""" };

    /// <summary>
    /// What was called.
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <summary>
    /// The connection to the server.
    /// </summary>
    public JsonRpc? Rpc { get; private set; }

    /// <inheritdoc/>
    public string Name => "Sample script";

    /// <inheritdoc/>
    public IEnumerable<string>? ConfigurationSections => null;

    /// <inheritdoc/>
    public object InitializationOptions => new { Depth = 3 };

    /// <inheritdoc/>
    public IEnumerable<string>? FilesToWatch => null;

    /// <inheritdoc/>
    public object MiddleLayer => this;

    /// <inheritdoc/>
    public object CustomMessageTarget => new OwnMessages();

    /// <inheritdoc/>
    public async Task OnLoadedAsync()
    {
        Calls.Add("loaded");
        await StartAsync.InvokeAsync(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    public async Task<Connection> ActivateAsync(CancellationToken token = default)
    {
        await Task.Yield();
        Calls.Add("activated");
        var streams = Server.Start();

        return new Connection(streams.Input, streams.Output);
    }

    /// <inheritdoc/>
    public Task AttachForCustomMessageAsync(JsonRpc rpc)
    {
        Rpc = rpc;

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task OnServerInitializedAsync()
    {
        Calls.Add("ready");

        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends the server.
    /// </summary>
    public Task EndAsync() => StopAsync.InvokeAsync(this, EventArgs.Empty);

    /// <inheritdoc/>
    public bool CanHandle(string methodName) => methodName == "textDocument/hover";

    /// <inheritdoc/>
    public Task HandleNotificationAsync(string methodName, JToken methodParam, Func<JToken, Task> sendNotification) => sendNotification(methodParam);

    /// <inheritdoc/>
    public async Task<JToken> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken>> sendRequest)
    {
        var answer = await sendRequest(methodParam);

        return JObject.Parse(answer.ToString().ToUpperInvariant().Replace("CONTENTS", "contents", StringComparison.Ordinal));
    }

    private sealed class OwnMessages
    {
        [JsonRpcMethod("script/double")]
        public int Double(int value) => value * 2;
    }
}
