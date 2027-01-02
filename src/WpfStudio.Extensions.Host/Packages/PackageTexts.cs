using System.Globalization;
using System.Reflection;
using System.Resources;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// The texts that a package keeps by number.
/// </summary>
internal static class PackageTexts
{
    // The name that the build tools for extensions give to the file.
    private const string FileName = "VSPackage.resources";

    /// <summary>
    /// Finds a text.
    /// </summary>
    /// <param name="library">The package's library.</param>
    /// <param name="id">The text's number.</param>
    public static string? Find(Assembly library, uint id)
    {
        var file = Array.Find(library.GetManifestResourceNames(), name => name.EndsWith(FileName, StringComparison.Ordinal));
        if (file is null)
        {
            return null;
        }

        var texts = new ResourceManager(file[..file.LastIndexOf('.')], library);

        return texts.GetString(id.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture);
    }
}
