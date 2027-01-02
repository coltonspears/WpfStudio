namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Another extension or a Visual Studio component that an extension needs.
/// </summary>
/// <param name="Id">The identifier of what is needed.</param>
/// <param name="DisplayName">Its name for people.</param>
/// <param name="Range">The versions that will do.</param>
public sealed record VsixDependency(string Id, string DisplayName, VersionRange Range);
