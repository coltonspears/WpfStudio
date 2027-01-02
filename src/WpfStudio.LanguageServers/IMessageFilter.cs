using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers;

/// <summary>
/// Stands between WpfStudio and a server, and may change what they tell each other.
/// </summary>
public interface IMessageFilter
{
    /// <summary>
    /// Whether it wants to see a message.
    /// </summary>
    /// <param name="method">The message's name.</param>
    bool Handles(string method);

    /// <summary>
    /// Passes on something that needs no answer, in either direction.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    /// <param name="send">Passes it on.</param>
    Task TellAsync(string method, JToken parameters, Func<JToken, Task> send);

    /// <summary>
    /// Passes on a question to the server.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    /// <param name="send">Passes it on.</param>
    /// <returns>The answer.</returns>
    Task<JToken?> AskAsync(string method, JToken parameters, Func<JToken, Task<JToken?>> send);
}
