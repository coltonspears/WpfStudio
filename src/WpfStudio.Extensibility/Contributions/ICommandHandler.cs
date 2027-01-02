namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Does the work of a command that was added to the IDE.
/// </summary>
public interface ICommandHandler
{
    /// <summary>
    /// Brings the command's text and state up to date, right before it is shown. Runs on the UI thread and answers from memory.
    /// </summary>
    void Refresh(ContributedCommand command)
    {
    }

    /// <summary>
    /// Runs the command.
    /// </summary>
    Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default);
}
