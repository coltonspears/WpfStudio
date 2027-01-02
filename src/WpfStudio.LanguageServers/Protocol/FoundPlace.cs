namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A place that a server has found, in either of the two forms that the protocol has for it.
/// </summary>
internal sealed record FoundPlace
{
    /// <summary>
    /// The file, in the simple form.
    /// </summary>
    public string? Uri { get; init; }

    /// <summary>
    /// The part of the file, in the simple form.
    /// </summary>
    public CodeRange? Range { get; init; }

    /// <summary>
    /// The file, in the longer form.
    /// </summary>
    public string? TargetUri { get; init; }

    /// <summary>
    /// The name in the declaration, in the longer form.
    /// </summary>
    public CodeRange? TargetSelectionRange { get; init; }
}
