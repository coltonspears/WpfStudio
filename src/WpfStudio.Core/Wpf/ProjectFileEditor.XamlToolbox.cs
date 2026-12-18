namespace WpfStudio.Core.Wpf;

/// <summary>What the project file itself says, for templates when MSBuild could not evaluate the project.</summary>
public sealed partial class ProjectFileEditor
{
    /// <summary>Whether the file references <paramref name="package"/>, whatever the letter case of its id.</summary>
    public bool References(string package) =>
        _project.Descendants().Any(e => e.Name.LocalName == "PackageReference" && string.Equals((string?)e.Attribute("Include"), package, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the file turns on nullable annotations.</summary>
    public bool DeclaresNullable => _project.Descendants().Any(e => e.Name.LocalName == "Nullable" && e.Value.Trim() is var value
        && (value.Equals("enable", StringComparison.OrdinalIgnoreCase) || value.Equals("annotations", StringComparison.OrdinalIgnoreCase)));
}
