namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// WpfStudio's own commands, under the names that Visual Studio gives to the same ones.
/// </summary>
public interface IIdeCommands
{
    /// <summary>
    /// Whether WpfStudio has a command and it can run now.
    /// </summary>
    /// <param name="name">The name, such as "File.SaveAll".</param>
    /// <returns>True when it can run.</returns>
    bool CanRun(string name);

    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <param name="name">The name, such as "File.SaveAll".</param>
    /// <param name="argument">What the command gets, such as the file for "File.OpenFile".</param>
    /// <returns>A task that ends when the command has run, or null when WpfStudio has no such command.</returns>
    Task? RunAsync(string name, string? argument);
}
