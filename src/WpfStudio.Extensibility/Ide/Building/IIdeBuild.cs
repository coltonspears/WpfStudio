namespace WpfStudio.Extensibility.Ide.Building;

/// <summary>
/// Builds the solution. Every member is called on the UI thread.
/// </summary>
public interface IIdeBuild
{
    /// <summary>
    /// Whether a build runs.
    /// </summary>
    bool IsBuilding { get; }

    /// <summary>
    /// Starts a build and waits for its end.
    /// </summary>
    /// <param name="action">What to do.</param>
    /// <param name="project">The project, or null for the whole solution.</param>
    /// <returns>Whether it succeeded.</returns>
    Task<bool> RunAsync(BuildAction action, string? project = null);

    /// <summary>
    /// Stops the build that runs.
    /// </summary>
    void Cancel();
}
