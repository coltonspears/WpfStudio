namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// The work behind a page of settings that was added to the IDE.
/// </summary>
public interface IOptionsPageHandler
{
    /// <summary>
    /// Loads the settings and makes the page's content.
    /// </summary>
    Task<object> OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves what the user changed. False when the page refuses, such as for an invalid value.
    /// </summary>
    Task<bool> ApplyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Goes back to what was saved last.
    /// </summary>
    Task CancelAsync(CancellationToken cancellationToken = default);
}
