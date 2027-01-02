using Newtonsoft.Json.Linq;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.Editing.Languages.Servers;

/// <summary>
/// Lets an extension see the messages between WpfStudio and its server.
/// </summary>
/// <param name="canHandle">Whether the extension wants to see a message.</param>
/// <param name="tell">Shows it one without an answer.</param>
/// <param name="ask">Shows it one with an answer.</param>
internal sealed class MiddleLayer(
    Func<string, bool> canHandle,
    Func<string, JToken, Func<JToken, Task>, Task> tell,
    Func<string, JToken, Func<JToken, Task<JToken>>, Task<JToken>> ask) : IMessageFilter
{
    /// <inheritdoc/>
    public bool Handles(string method) => canHandle(method);

    /// <inheritdoc/>
    public Task TellAsync(string method, JToken parameters, Func<JToken, Task> send) => tell(method, parameters, send);

    /// <inheritdoc/>
    public async Task<JToken?> AskAsync(string method, JToken parameters, Func<JToken, Task<JToken?>> send) =>
        await ask(method, parameters, async changed => await send(changed) ?? JValue.CreateNull());
}
