using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Passes on what a server says to the user.
/// </summary>
/// <param name="description">The server.</param>
/// <param name="services">The window.</param>
internal sealed class ServerMessages(ServerDescription description, ServerServices services)
{
    private const int Error = 1;
    private const int Warning = 2;

    /// <summary>
    /// Writes to the server's log.
    /// </summary>
    /// <param name="text">The text.</param>
    public void Log(string text) => services.Output.Write(description.Name, text + Environment.NewLine);

    /// <summary>
    /// Shows a message. Mere information goes to the log, because it comes often.
    /// </summary>
    /// <param name="message">The message.</param>
    public void Show(UserMessage message)
    {
        Log(message.Message);
        if (message.Type is Error or Warning)
        {
            services.InfoBars.Show(BarOf(message));
        }
    }

    /// <summary>
    /// Shows a question.
    /// </summary>
    /// <param name="message">The question with its answers.</param>
    /// <returns>The chosen answer. Null when the user closed the question.</returns>
    public async Task<JObject?> AskAsync(UserMessage message)
    {
        if (message.Actions is not { Count: > 0 } answers)
        {
            Show(message);

            return null;
        }

        var chosen = new TaskCompletionSource<JObject?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var bar = services.InfoBars.Show(BarOf(message) with
        {
            Actions = [.. answers.Select(answer => new InfoBarAction(answer.Part("title")?.Value<string>() ?? "", () => ChooseAsync(answer)))],
            Closed = () => chosen.TrySetResult(null)
        });

        return await chosen.Task;

        Task ChooseAsync(JObject answer)
        {
            chosen.TrySetResult(answer);

            return Task.CompletedTask;
        }
    }

    private InfoBarContribution BarOf(UserMessage message) => new(
        $"{description.Name}: {message.Message}",
        message.Type switch
        {
            Error   => InfoBarKind.Error,
            Warning => InfoBarKind.Warning,
            _       => InfoBarKind.Information
        },
        description.Owner);
}
