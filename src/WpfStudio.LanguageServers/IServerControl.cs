namespace WpfStudio.LanguageServers;

/// <summary>
/// Starts and ends a server. Every member can be called from any thread.
/// </summary>
public interface IServerControl
{
    /// <summary>
    /// Starts the server unless it runs.
    /// </summary>
    Task StartAsync();

    /// <summary>
    /// Ends the server if it runs.
    /// </summary>
    Task StopAsync();
}
