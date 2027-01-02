using Microsoft.VisualStudio.Imaging.Interop;

namespace Microsoft.VisualStudio.Imaging;

/// <summary>
/// Which of WpfStudio's icons each named picture is.
/// </summary>
internal static class OwnImages
{
    public static readonly Guid Catalog = new("b0f2a3cf-9d1d-4e0c-8a0a-6f1f8c0f7a11");

    // The pictures of files have an id of WpfStudio's own, under which each ending gets the next number.
    private static readonly Guid FileCatalog = new("5b1c6f0e-3d2a-4f7b-9c48-2e6a7d90b3c5");
    private static readonly List<string> s_files = [];

    /// <summary>
    /// Draws an icon of WpfStudio by its name.
    /// </summary>
    public static Func<string, System.Windows.Media.ImageSource> Draw { get; set; }

    /// <summary>
    /// Finds the icon for a number of Visual Studio's catalogue.
    /// </summary>
    public static Func<int, string> CatalogGlyph { get; set; }

    public static ImageMoniker Moniker(int id)
    {
        return new ImageMoniker { Guid = Catalog, Id = id };
    }

    /// <summary>
    /// The picture that stands for files like this one.
    /// </summary>
    public static ImageMoniker OfFile(string file)
    {
        var name = System.IO.Path.GetExtension(file) is { Length: > 1 } ending ? ending : System.IO.Path.GetFileName(file);
        lock (s_files)
        {
            var index = s_files.FindIndex(known => known.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                index = s_files.Count;
                s_files.Add(name);
            }

            return new ImageMoniker { Guid = FileCatalog, Id = index + 1 };
        }
    }

    /// <summary>
    /// The name or ending of the files that a picture stands for. Null when it is another picture.
    /// </summary>
    public static string FileOf(ImageMoniker moniker)
    {
        lock (s_files)
        {
            return moniker.Guid == FileCatalog && moniker.Id > 0 && moniker.Id <= s_files.Count ? s_files[moniker.Id - 1] : null;
        }
    }

    public static string GlyphOf(ImageMoniker moniker)
    {
        if (moniker.Guid == FileCatalog)
        {
            return "File";
        }

        return moniker.Guid == Catalog ? KnownImages.GlyphOf(moniker.Id) : CatalogGlyph?.Invoke(moniker.Id);
    }

    /// <summary>
    /// The kind of symbol that a picture stands for, such as "method". Null when it is another picture.
    /// </summary>
    public static string KindOf(ImageMoniker moniker)
    {
        return moniker.Guid == Catalog ? KnownImages.KindOf(moniker.Id) : null;
    }

    public static System.Windows.Media.ImageSource ImageOf(ImageMoniker moniker)
    {
        return ImageOf(GlyphOf(moniker));
    }

    public static System.Windows.Media.ImageSource ImageOf(string glyph)
    {
        return string.IsNullOrEmpty(glyph) ? null : Draw?.Invoke(glyph);
    }
}
