namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Says which files something is for.
/// </summary>
public sealed record DocumentFilter
{
    public Editor.DocumentType? DocumentType { get; internal init; }

    public string Pattern { get; internal init; }

    public bool RelativePath { get; internal init; }

    public static DocumentFilter FromDocumentType(Editor.DocumentType documentType) => new() { DocumentType = documentType };

    public static DocumentFilter FromDocumentType(Editor.DocumentTypeConfiguration documentType) => new() { DocumentType = documentType.Name };

    /// <summary>
    /// Files by their names.
    /// </summary>
    /// <param name="pattern">The names, such as **/*.cs.</param>
    /// <param name="relativePath">Whether the folder of the solution is left out of them.</param>
    public static DocumentFilter FromGlobPattern(string pattern, bool relativePath) => new() { Pattern = pattern, RelativePath = relativePath };
}
