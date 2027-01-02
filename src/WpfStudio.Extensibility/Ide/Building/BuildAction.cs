namespace WpfStudio.Extensibility.Ide.Building;

/// <summary>
/// What a build does.
/// </summary>
public enum BuildAction
{
    /// <summary>
    /// Makes what is out of date.
    /// </summary>
    Build,

    /// <summary>
    /// Makes everything again.
    /// </summary>
    Rebuild,

    /// <summary>
    /// Deletes what was made.
    /// </summary>
    Clean
}
