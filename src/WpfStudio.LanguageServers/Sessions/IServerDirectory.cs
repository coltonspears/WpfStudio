namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Finds the servers for a file. It is used on the UI thread.
/// </summary>
internal interface IServerDirectory
{
    /// <summary>
    /// Finds the servers that know an open file, and makes sure that they know the present text of every open file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="ability">What they have to be able to do, one of <see cref="Ability"/>.</param>
    IReadOnlyList<KnownText> Find(string path, string ability);
}
