namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Another extension that one brings along or needs.
/// </summary>
/// <param name="Id">The identifier of the other extension.</param>
/// <param name="Name">Its name for people.</param>
public sealed record Companion(string Id, string Name)
{
    /// <summary>
    /// Whether the extension doesn't work without it. Otherwise it belongs to a pack.
    /// </summary>
    public bool IsNeeded { get; init; }
}
