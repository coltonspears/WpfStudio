using System.Text;
using System.Text.Json;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Reads everything a package tells about itself. It never runs or loads the package's code.
/// </summary>
public sealed class VsixInspector
{
    private readonly VsixArchive _archive;
    private readonly List<string> _problems = [];

    private VsixInspector(VsixArchive archive) => _archive = archive;

    /// <summary>
    /// Reads a package file.
    /// </summary>
    /// <exception cref="InvalidVsixException">The file is no package, or its manifest can't be read.</exception>
    public static VsixContents Inspect(string path)
    {
        using var archive = VsixArchive.Open(path);

        return Inspect(archive);
    }

    /// <summary>
    /// Reads an open package.
    /// </summary>
    /// <exception cref="InvalidVsixException">Its manifest is missing or can't be read.</exception>
    public static VsixContents Inspect(VsixArchive archive) => new VsixInspector(archive).Inspect();

    private VsixContents Inspect()
    {
        if (!_archive.Contains(VsixManifestReader.FileName))
        {
            throw new InvalidVsixException("The package has no extension.vsixmanifest, so it isn't a Visual Studio extension. Extensions for VS Code use the same file name ending and don't work here.");
        }

        var manifest = VsixManifestReader.Read(new MemoryStream(_archive.Read(VsixManifestReader.FileName)));
        var registration = ReadRegistration(manifest);
        var assemblies = _archive.Files.Where(file => file.HasExtension(".dll") || file.HasExtension(".exe")).ToList();
        var exported = manifest.Assets
            .Where(asset => asset.HasParts && asset.Path.Length > 0)
            .Select(asset => asset.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return new VsixContents
        {
            Manifest = manifest with { IsNewModel = manifest.IsNewModel || _archive.Contains(".vsextension/extension.json") },
            Files = _archive.Files,
            IsSigned = _archive.IsSigned,
            LicenseText = ReadLicense(manifest),
            Registration = registration,
            Menus = [.. registration.Menus.Select(menu => ReadMenus(menu, registration)).OfType<PackageMenus>()],
            Parts = [.. exported.Where(_archive.Contains).SelectMany(path => ExportedPartReader.Read(_archive.Read(path)).Select(part => part with { Library = path }))],
            Assemblies = [.. assemblies.Select(ReadUses).OfType<AssemblyUse>()],
            PackMembers = [.. _archive.Files.Where(file => file.HasExtension(PackReader.FileEnding) && !file.Path.Contains('/')).SelectMany(ReadPack)],
            Settings = [.. registration.SettingsManifests.SelectMany(ReadSettings)],
            Problems = _problems
        };
    }

    private AssemblyUse? ReadUses(VsixFile file) => ApiUseReader.Read(_archive.Read(file.Path)) is { } uses ? uses with { Path = file.Path } : null;

    private IReadOnlyList<Companion> ReadPack(VsixFile file)
    {
        try
        {
            return PackReader.Read(_archive.Read(file.Path));
        }
        catch (JsonException error)
        {
            _problems.Add($"{file.Path}, which names the extensions of the pack, can't be read: {error.Message}");

            return [];
        }
    }

    private IReadOnlyList<DeclaredCategory> ReadSettings(string path)
    {
        if (!_archive.Contains(path))
        {
            _problems.Add($"{path}, which describes settings, isn't in the package.");

            return [];
        }

        try
        {
            return SettingsManifestReader.Read(_archive.Read(path));
        }
        catch (JsonException error)
        {
            _problems.Add($"{path}, which describes settings, can't be read: {error.Message}");

            return [];
        }
    }

    private ExtensionRegistration ReadRegistration(VsixManifest manifest)
    {
        var listed = manifest.Assets
            .Where(asset => asset.IsOfType(VsixAsset.PackageType) && asset.Path.EndsWith(".pkgdef", StringComparison.OrdinalIgnoreCase))
            .Select(asset => asset.Path)
            .ToList();
        var files = listed.Count > 0 ? listed : _archive.Files.Where(file => file.HasExtension(".pkgdef") && !file.Path.Contains('/')).Select(file => file.Path);

        return RegistrationReader.Merge([.. files.Distinct(StringComparer.OrdinalIgnoreCase).Select(ReadRegistrationFile).OfType<ExtensionRegistration>()]);
    }

    private ExtensionRegistration? ReadRegistrationFile(string path)
    {
        if (!_archive.Contains(path))
        {
            _problems.Add($"The manifest names \"{path}\", which isn't in the package.");

            return null;
        }

        return RegistrationReader.Read(PkgdefReader.Read(_archive.Read(path)), FolderOf(path));
    }

    private PackageMenus? ReadMenus(MenuRegistration menu, ExtensionRegistration registration)
    {
        var package = registration.Packages.FirstOrDefault(package => package.Id == menu.Package);
        if (package is null || !_archive.Contains(package.Assembly))
        {
            _problems.Add($"The assembly with the menus of package {menu.Package} wasn't found.");

            return null;
        }

        var table = EmbeddedResources
            .Read(_archive.Read(package.Assembly))
            .SelectMany(ResourceTable.ReadBinary)
            .FirstOrDefault(entry => entry.Name.Equals(menu.ResourceName, StringComparison.OrdinalIgnoreCase));
        if (table is null)
        {
            _problems.Add($"{package.Assembly} has no menu table named \"{menu.ResourceName}\".");

            return null;
        }

        try
        {
            return new PackageMenus(menu.Package, CommandTableReader.Read(table.Content));
        }
        catch (InvalidCommandTableException error)
        {
            _problems.Add($"The menus of {package.Assembly} can't be read: {error.Message}");

            return null;
        }
    }

    private string ReadLicense(VsixManifest manifest)
    {
        if (manifest.License.Length == 0 || !IsText(manifest.License) || !_archive.Contains(manifest.License))
        {
            return "";
        }

        using var reader = new StreamReader(new MemoryStream(_archive.Read(manifest.License)), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }

    private static bool IsText(string path) => Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md" or "";

    private static string FolderOf(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
}
