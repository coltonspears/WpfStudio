using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Templates;

/// <summary>
/// Finds the templates of an extension.
/// </summary>
public static class TemplateFolders
{
    private const string UnpackedEnding = ".files";

    /// <summary>
    /// The <c>.vstemplate</c> files that an extension brings. Those in ZIP files are unpacked beside the ZIP the first time.
    /// </summary>
    /// <param name="folder">The extension's folder.</param>
    /// <param name="manifest">What the extension says about itself.</param>
    /// <returns>The files.</returns>
    public static IReadOnlyList<string> Find(string folder, VsixManifest manifest)
    {
        var root = Path.GetFullPath(folder);
        List<string> found = [];
        foreach (var asset in manifest.Assets.Where(asset => asset.IsOfType(VsixAsset.ProjectTemplateType) || asset.IsOfType(VsixAsset.ItemTemplateType)))
        {
            var place = Path.GetFullPath(Path.Combine(root, asset.Path));
            if (!place.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.Exists(place))
            {
                place = Path.GetDirectoryName(place) ?? place;
            }

            if (Directory.Exists(place))
            {
                Unpack(place);
                found.AddRange(Directory.EnumerateFiles(place, "*.vstemplate", SearchOption.AllDirectories));
            }
        }

        return [.. found.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static void Unpack(string place)
    {
        foreach (var zip in Directory.GetFiles(place, "*.zip", SearchOption.AllDirectories))
        {
            var target = zip + UnpackedEnding;
            if (Directory.Exists(target))
            {
                continue;
            }

            // It gets its name only once it is complete, so that a half unpacked one is never taken for a whole one.
            var unfinished = target + ".new";
            if (Directory.Exists(unfinished))
            {
                Directory.Delete(unfinished, recursive: true);
            }

            using (var archive = VsixArchive.Open(zip))
            {
                archive.ExtractTo(unfinished);
            }

            Directory.Move(unfinished, target);
        }
    }
}
