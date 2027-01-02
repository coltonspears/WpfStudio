namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// How well WpfStudio supports something an extension uses.
/// </summary>
public enum ApiSupport
{
    /// <summary>
    /// It does what extensions expect.
    /// </summary>
    Works,

    /// <summary>
    /// It works with limits that its note names.
    /// </summary>
    Partial,

    /// <summary>
    /// It can be called, and answers that it isn't supported.
    /// </summary>
    Unsupported,

    /// <summary>
    /// It isn't there, so the code that uses it fails when it runs.
    /// </summary>
    Missing
}
