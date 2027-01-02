using System.IO.Compression;

namespace WpfStudio.Extensions.Tests.Studio;

/// <summary>
/// Writes packages for extensions made for WpfStudio.
/// </summary>
internal static class TestPackages
{
    /// <summary>
    /// Writes one that names a library.
    /// </summary>
    /// <param name="file">The package.</param>
    /// <param name="library">The library.</param>
    public static void WriteStudio(string file, string library)
    {
        using var package = ZipFile.Open(file, ZipArchiveMode.Create);
        package.CreateEntryFromFile(library, Path.GetFileName(library));
        using var manifest = new StreamWriter(package.CreateEntry("extension.vsixmanifest").Open());
        manifest.Write($"""
            <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
              <Metadata>
                <Identity Id="Sample.Studio" Version="1.0" Language="en-US" Publisher="Ada Example" />
                <DisplayName>Sample Studio</DisplayName>
                <Description>Has nothing.</Description>
              </Metadata>
              <Installation><InstallationTarget Id="WpfStudio" Version="[0.1,)" /></Installation>
              <Assets><Asset Type="WpfStudio.Extension" Path="{Path.GetFileName(library)}" /></Assets>
            </PackageManifest>
            """);
    }
}
