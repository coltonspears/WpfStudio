using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Reads both forms of the manifest: the one since Visual Studio 2012 and the one of Visual Studio 2010. Element names are
/// compared without their namespace, because publishers mix the two.
/// </summary>
public static class VsixManifestReader
{
    /// <summary>
    /// The manifest's file name in every package.
    /// </summary>
    public const string FileName = "extension.vsixmanifest";

    private const string NewModel = "VisualStudio.Extensibility";

    /// <summary>
    /// Reads a manifest.
    /// </summary>
    /// <exception cref="InvalidVsixException">It isn't a manifest, or names no identifier.</exception>
    public static VsixManifest Read(Stream stream)
    {
        var root = Load(stream);
        var manifest = root.Name.LocalName == "Vsix" ? ReadFirstForm(root) : ReadSecondForm(root);
        if (manifest.Id.Length == 0)
        {
            throw new InvalidVsixException("The package's manifest names no identifier.");
        }

        return manifest;
    }

    private static XElement Load(Stream stream)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4_000_000
        };
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            var root = XDocument.Load(reader).Root;
            if (root is not null && root.Name.LocalName is "PackageManifest" or "Vsix")
            {
                return root;
            }
        }
        catch (XmlException error)
        {
            throw new InvalidVsixException($"The package's manifest can't be read: {error.Message}", error);
        }

        throw new InvalidVsixException("The package's manifest isn't one of a Visual Studio extension.");
    }

    private static VsixManifest ReadSecondForm(XElement root)
    {
        var metadata = root.Child("Metadata") ?? root;
        var identity = metadata.Child("Identity") ?? throw new InvalidVsixException("The package's manifest names no identifier.");
        var installation = root.Child("Installation");
        var id = identity.Value("Id");

        return new VsixManifest
        {
            Id = id,
            Version = identity.Value("Version"),
            Publisher = identity.Value("Publisher"),
            DisplayName = metadata.Text("DisplayName") is { Length: > 0 } name ? name : id,
            Description = metadata.Text("Description"),
            MoreInfo = metadata.Text("MoreInfo"),
            License = metadata.Text("License"),
            ReleaseNotes = metadata.Text("ReleaseNotes"),
            Icon = metadata.Text("Icon"),
            Tags = ReadTags(metadata.Text("Tags")),
            IsPreview = metadata.Text("Preview").Equals("true", StringComparison.OrdinalIgnoreCase),
            IsNewModel = installation?.Value("ExtensionType").StartsWith(NewModel, StringComparison.OrdinalIgnoreCase) == true,
            Targets = [.. installation.Children("InstallationTarget").Select(ReadTarget)],
            Dependencies = [.. root.Child("Dependencies").Children("Dependency").Select(ReadDependency)],
            Prerequisites = [.. root.Child("Prerequisites").Children("Prerequisite").Select(ReadDependency)],
            Assets = [.. root.Child("Assets").Children("Asset").Select(ReadAsset)]
        };
    }

    private static VsixAsset ReadAsset(XElement asset) => new(asset.Value("Type"), PlainPath(asset.Value("Path")));

    private static VsixManifest ReadFirstForm(XElement root)
    {
        var identifier = root.Child("Identifier") ?? throw new InvalidVsixException("The package's manifest names no identifier.");
        var id = identifier.Value("Id");

        return new VsixManifest
        {
            Id = id,
            Version = identifier.Text("Version"),
            Publisher = identifier.Text("Author"),
            DisplayName = identifier.Text("Name") is { Length: > 0 } name ? name : id,
            Description = identifier.Text("Description"),
            MoreInfo = identifier.Text("MoreInfoUrl"),
            License = identifier.Text("License"),
            Icon = identifier.Text("Icon"),
            Targets =
            [
                .. identifier
                    .Child("SupportedProducts")
                    .Children("VisualStudio")
                    .Select(product => new VsixInstallationTarget("Microsoft.VisualStudio.Pro", VersionRange.Parse(product.Value("Version")), null))
            ],
            Dependencies = [.. root.Child("References").Children("Reference").Select(ReadDependency)],
            Assets = [.. root.Child("Content")?.Elements().Select(ReadContent) ?? []]
        };
    }

    private static VsixAsset ReadContent(XElement content)
    {
        var type = content.Name.LocalName switch
        {
            "VsPackage"       => VsixAsset.PackageType,
            "MefComponent"    => VsixAsset.MefComponentType,
            "ProjectTemplate" => VsixAsset.ProjectTemplateType,
            "ItemTemplate"    => VsixAsset.ItemTemplateType,
            "CustomExtension" => content.Value("Type"),
            var other         => other
        };

        return new VsixAsset(type, PlainPath(content.Value.Trim()));
    }

    private static VsixInstallationTarget ReadTarget(XElement target) =>
        new(target.Value("Id"), VersionRange.Parse(target.Value("Version")), target.Text("ProductArchitecture") is { Length: > 0 } text ? text : null);

    private static VsixDependency ReadDependency(XElement dependency)
    {
        var id = dependency.Value("Id");
        var name = dependency.Value("DisplayName") is { Length: > 0 } text ? text : dependency.Text("Name");
        var range = dependency.Value("Version") is { Length: > 0 } version ? version : dependency.Value("MinVersion");

        return new VsixDependency(id, name.Length > 0 ? name : id, VersionRange.Parse(range));
    }

    private static IReadOnlyList<string> ReadTags(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // A manifest that wasn't built keeps its placeholder, such as |Package;PkgdefProjectOutputGroup|. It names no file.
    private static string PlainPath(string path) => path.StartsWith('|') ? "" : path.Replace('\\', '/');
}
