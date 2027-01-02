namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// The editors that extensions have something to do with.
/// </summary>
internal interface IOpenSessions
{
    /// <summary>
    /// The editor of a file: the one with the keyboard if there are two.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Null while no extension has anything to do with it.</returns>
    ViewSession? Find(string path);
}
