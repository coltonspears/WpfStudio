namespace WpfStudio.Extensibility.Ide.Building;

/// <summary>
/// How a build ended.
/// </summary>
public enum BuildResultKind
{
    /// <summary>
    /// Everything was built.
    /// </summary>
    Succeeded,

    /// <summary>
    /// There were errors.
    /// </summary>
    Failed,

    /// <summary>
    /// The user stopped it.
    /// </summary>
    Cancelled
}
