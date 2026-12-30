namespace WpfStudio.App.Features.Api;

/// <summary>
/// What a <see cref="KeyValueTableViewModel"/> asks for in its boxes, and what more its rows can hold.
/// </summary>
public sealed record KeyValueTableOptions
{
    /// <summary>
    /// What a name is called in this table, such as "Header".
    /// </summary>
    public string KeyPlaceholder { get; init; } = "Key";

    /// <summary>
    /// What a value is called in this table.
    /// </summary>
    public string ValuePlaceholder { get; init; } = "Value";

    /// <summary>
    /// A row can be marked as secret, which hides its value on screen and keeps it out of exports.
    /// </summary>
    public bool CanMarkSecrets { get; init; }

    /// <summary>
    /// Asks for the file a row uploads. Null for a table whose values are never files.
    /// </summary>
    public Func<Task<string?>>? PickFile { get; init; }

    /// <summary>
    /// A row's value can be the path of a file to upload.
    /// </summary>
    public bool CanPickFiles => PickFile is not null;
}
