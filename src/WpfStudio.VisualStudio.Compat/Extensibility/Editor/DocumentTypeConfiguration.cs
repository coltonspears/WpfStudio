namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A kind of file that an extension adds.
/// </summary>
public sealed record DocumentTypeConfiguration : IVisualStudioContributionProperty
{
    public DocumentTypeConfiguration(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public string[] FileExtensions { get; set; }

    public DocumentType? BaseDocumentType { get; set; }
}
