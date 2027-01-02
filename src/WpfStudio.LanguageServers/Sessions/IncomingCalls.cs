using Newtonsoft.Json.Linq;
using StreamJsonRpc;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Answers what a server asks and tells. The connection calls it in the background.
/// </summary>
/// <param name="server">The server.</param>
/// <param name="services">The window.</param>
internal sealed class IncomingCalls(RunningServer server, ServerServices services)
{
    private const string Publish = "textDocument/publishDiagnostics";

    /// <summary>
    /// Takes the problems of a file.
    /// </summary>
    /// <param name="parameters">The message.</param>
    [JsonRpcMethod(Publish, UseSingleObjectParameterDeserialization = true)]
    public Task PublishAsync(JToken parameters) =>
        server.Description.Filter is { } filter && filter.Handles(Publish) ? filter.TellAsync(Publish, parameters, TakeAsync) : TakeAsync(parameters);

    /// <summary>
    /// Writes to the log.
    /// </summary>
    /// <param name="parameters">The message.</param>
    [JsonRpcMethod("window/logMessage", UseSingleObjectParameterDeserialization = true)]
    public void Log(JToken parameters) => server.Messages.Log(Json.Read<UserMessage>(parameters)?.Message ?? "");

    /// <summary>
    /// Shows a message.
    /// </summary>
    /// <param name="parameters">The message.</param>
    [JsonRpcMethod("window/showMessage", UseSingleObjectParameterDeserialization = true)]
    public void Show(JToken parameters)
    {
        if (Json.Read<UserMessage>(parameters) is { } message)
        {
            services.Ui.Post(() => server.Messages.Show(message));
        }
    }

    /// <summary>
    /// Asks the user something.
    /// </summary>
    /// <param name="parameters">The message.</param>
    /// <returns>The chosen answer.</returns>
    [JsonRpcMethod("window/showMessageRequest", UseSingleObjectParameterDeserialization = true)]
    public Task<JObject?> AskAsync(JToken parameters) =>
        Json.Read<UserMessage>(parameters) is { } message ? services.Ui.RunAsync(() => server.Messages.AskAsync(message)) : Task.FromResult<JObject?>(null);

    /// <summary>
    /// Changes files.
    /// </summary>
    /// <param name="parameters">The message.</param>
    /// <returns>Whether it was done.</returns>
    [JsonRpcMethod("workspace/applyEdit", UseSingleObjectParameterDeserialization = true)]
    public async Task<JObject> ApplyAsync(JToken parameters)
    {
        var isDone = Json.Read<WorkspaceEdit>(parameters.Part("edit")) is { } edit && await services.Ui.RunAsync(() => server.Edits.ApplyAsync(edit));

        return new JObject
        {
            ["applied"] = isDone
        };
    }

    /// <summary>
    /// Looks up settings.
    /// </summary>
    /// <param name="parameters">The message.</param>
    /// <returns>The settings of each section that was asked for.</returns>
    [JsonRpcMethod("workspace/configuration", UseSingleObjectParameterDeserialization = true)]
    public JArray Configure(JToken parameters) =>
        [.. (parameters.Part("items") as JArray ?? []).Select(item => server.Settings.Find(item.Part("section")?.Value<string>()) ?? JValue.CreateNull())];

    /// <summary>
    /// Names the folder of the solution.
    /// </summary>
    [JsonRpcMethod("workspace/workspaceFolders")]
    public JToken ListFolders() => server.Root is { } root ? RunningServer.FoldersOf(root) : JValue.CreateNull();

    /// <summary>
    /// Hears that the server would like to be asked more than it said at first. Nothing of that is offered to it, so there is nothing to do.
    /// </summary>
    /// <param name="parameters">The message.</param>
    [JsonRpcMethod("client/registerCapability", UseSingleObjectParameterDeserialization = true)]
    public JToken Register(JToken parameters) => JValue.CreateNull();

    /// <summary>
    /// Hears that the server takes that back.
    /// </summary>
    /// <param name="parameters">The message.</param>
    [JsonRpcMethod("client/unregisterCapability", UseSingleObjectParameterDeserialization = true)]
    public JToken Unregister(JToken parameters) => JValue.CreateNull();

    private Task TakeAsync(JToken parameters)
    {
        if (Json.Read<PublishedProblems>(parameters) is { } message)
        {
            services.Ui.Post(() => server.Problems.Take(message, FindText));
        }

        return Task.CompletedTask;
    }

    private SentText? FindText(string path) => server.Texts.Find(path);
}
