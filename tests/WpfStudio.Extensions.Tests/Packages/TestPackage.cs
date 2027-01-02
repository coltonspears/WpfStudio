using System.IO.Compression;
using System.Text;

namespace WpfStudio.Extensions.Tests.Packages;

/// <summary>
/// Builds packages in memory.
/// </summary>
internal static class TestPackage
{
    public const string Manifest = """
        <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
          <Metadata>
            <Identity Id="Sample.1234" Version="1.2.3" Language="en-US" Publisher="Ada Example" />
            <DisplayName>Sample Extension</DisplayName>
            <Description xml:space="preserve">Shows things.</Description>
            <License>LICENSE.txt</License>
            <Tags>one, two;three</Tags>
            <Preview>true</Preview>
          </Metadata>
          <Installation>
            <InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,18.0)"><ProductArchitecture>amd64</ProductArchitecture></InstallationTarget>
          </Installation>
          <Dependencies><Dependency Id="Other.Extension" DisplayName="Other" Version="[2.0,)" /></Dependencies>
          <Prerequisites><Prerequisite Id="Microsoft.VisualStudio.Component.CoreEditor" Version="[17.0,)" DisplayName="Editor" /></Prerequisites>
          <Assets>
            <Asset Type="Microsoft.VisualStudio.VsPackage" d:Source="Project" Path="Sample.pkgdef" />
            <Asset Type="Microsoft.VisualStudio.MefComponent" Path="Sample.dll" />
          </Assets>
        </PackageManifest>
        """;

    public static MemoryStream Zip(params (string Path, string Content)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                using var entry = zip.CreateEntry(path).Open();
                entry.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        stream.Position = 0;

        return stream;
    }
}
