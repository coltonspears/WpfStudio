namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A section of a registration file, which Visual Studio reads as a registry key.
/// </summary>
/// <param name="Path">The key below the root, such as <c>Packages\{guid}</c>.</param>
/// <param name="Values">The values it sets.</param>
public sealed record PkgdefSection(string Path, IReadOnlyList<PkgdefValue> Values)
{
    /// <summary>
    /// The key's parts.
    /// </summary>
    public IReadOnlyList<string> Parts { get; } = Path.Split('\\', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The section's default value.
    /// </summary>
    public string Default => Text("");

    /// <summary>
    /// The text of a value, or empty text.
    /// </summary>
    public string Text(string name) => Find(name)?.Text ?? "";

    /// <summary>
    /// The number of a value, or null.
    /// </summary>
    public long? Number(string name) => Find(name)?.Number;

    /// <summary>
    /// The GUID of a value, or null.
    /// </summary>
    public Guid? Id(string name) => Guid.TryParse(Text(name), out var id) ? id : null;

    private PkgdefValue? Find(string name) =>
        Values.LastOrDefault(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
