namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// How well an extension is expected to work.
/// </summary>
public enum CompatibilityVerdict
{
    /// <summary>
    /// Everything it uses is supported.
    /// </summary>
    Good,

    /// <summary>
    /// It should run, and some of its features won't work.
    /// </summary>
    Partly,

    /// <summary>
    /// Much of what it needs is missing.
    /// </summary>
    Poor,

    /// <summary>
    /// Its publisher's terms don't allow it in other products.
    /// </summary>
    Refused
}
