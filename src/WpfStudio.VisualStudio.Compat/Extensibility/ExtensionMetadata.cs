namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What an extension is called, and by whom it is.
/// </summary>
public record ExtensionMetadata
{
    public ExtensionMetadata(string id, Version version, string publisherName, string displayName, string description)
    {
        Id = id;
        Version = version;
        PublisherName = publisherName;
        DisplayName = displayName;
        Description = description;
    }

    public string Id { get; }

    public Version Version { get; }

    public string PublisherName { get; }

    public string DisplayName { get; }

    public string Description { get; }

    public string Icon { get; init; }

    public string PreviewImage { get; init; }

    public string[] Tags { get; init; }

    public bool Preview { get; init; }

    public string License { get; init; }

    public string MoreInfo { get; init; }

    public string ReleaseNotes { get; init; }

    public string InstallationTargetVersion { get; init; }

    public DotnetTarget[] DotnetTargetVersions { get; init; }
}
