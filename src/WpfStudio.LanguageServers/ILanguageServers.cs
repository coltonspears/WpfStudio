namespace WpfStudio.LanguageServers;

/// <summary>
/// Runs language servers while files that they know are open. Every member is called on the UI thread.
/// </summary>
public interface ILanguageServers
{
    /// <summary>
    /// Makes a server known. It starts with the first file it knows, which may be open already.
    /// </summary>
    /// <param name="launcher">What starts it.</param>
    void Add(IServerLauncher launcher);

    /// <summary>
    /// Ends every server.
    /// </summary>
    Task StopAsync();
}
