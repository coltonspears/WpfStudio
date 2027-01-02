namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Makes the content of a pane that was added to the IDE.
/// </summary>
public interface IPaneHandler
{
    /// <summary>
    /// Makes the content. Called once, when the pane is shown for the first time.
    /// </summary>
    Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default);
}
