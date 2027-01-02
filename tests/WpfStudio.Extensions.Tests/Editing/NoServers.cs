using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Runs no language servers.
/// </summary>
internal sealed class NoServers : ILanguageServers
{
    /// <inheritdoc/>
    public void Add(IServerLauncher launcher)
    {
    }

    /// <inheritdoc/>
    public Task StopAsync() => Task.CompletedTask;
}
