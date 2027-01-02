namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// Does commands of the editor in its own way.
/// </summary>
public interface ICommandHelper
{
    /// <summary>
    /// Does a command in an open file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="command">The command.</param>
    /// <returns>False when it has nothing for this command, so that WpfStudio does it.</returns>
    bool TryRun(string path, CodeCommand command);
}
