namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// The base of the class that Visual Studio's build tools write for the commands of an extension. See <see cref="CommandSet"/>.
/// </summary>
public class CommandSetFactory
{
    public CommandSetFactory(IServiceProvider serviceProvider)
    {
    }

    public virtual Task InitializeCommandsAsync(CommandSet commandSet) => Task.CompletedTask;
}
