namespace WpfStudio.Extensions.Packages;

/// <summary>
/// What a package says about itself in <c>extension.vsixmanifest</c>.
/// </summary>
public sealed record VsixManifest
{
    /// <summary>
    /// The identifier that stays the same over all versions.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The version as the manifest writes it.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// The name for people.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Who published it.
    /// </summary>
    public string Publisher { get; init; } = "";

    /// <summary>
    /// What it does.
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// The address of its home page.
    /// </summary>
    public string MoreInfo { get; init; } = "";

    /// <summary>
    /// The file in the package that holds the licence.
    /// </summary>
    public string License { get; init; } = "";

    /// <summary>
    /// The file or address with its release notes.
    /// </summary>
    public string ReleaseNotes { get; init; } = "";

    /// <summary>
    /// The file in the package with its icon.
    /// </summary>
    public string Icon { get; init; } = "";

    /// <summary>
    /// The search words of its publisher.
    /// </summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Whether the publisher calls this version a preview.
    /// </summary>
    public bool IsPreview { get; init; }

    /// <summary>
    /// Whether the extension uses the newer model, whose extensions run in a process of their own in Visual Studio.
    /// </summary>
    public bool IsNewModel { get; init; }

    /// <summary>
    /// The products it is made for.
    /// </summary>
    public IReadOnlyList<VsixInstallationTarget> Targets { get; init; } = [];

    /// <summary>
    /// Whether it is only for SQL Server Management Studio, which is built on Visual Studio and takes the same packages.
    /// </summary>
    public bool IsForManagementStudio => Targets.Count > 0 && Targets.All(target => target.Id.Contains("Ssms", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The extensions it needs.
    /// </summary>
    public IReadOnlyList<VsixDependency> Dependencies { get; init; } = [];

    /// <summary>
    /// The Visual Studio components it needs.
    /// </summary>
    public IReadOnlyList<VsixDependency> Prerequisites { get; init; } = [];

    /// <summary>
    /// What it contributes.
    /// </summary>
    public IReadOnlyList<VsixAsset> Assets { get; init; } = [];
}
