using System.Globalization;

namespace WpfStudio.Core.Resx;

/// <summary>One culture's file of a family: <c>Strings.fr.resx</c> is French, the neutral file has an empty culture.</summary>
public sealed record ResxCultureFile(string Culture, string Path)
{
    public bool IsNeutral => Culture.Length == 0;
    /// <summary>"French (fr)", or "Neutral" for the file the others fall back to.</summary>
    public string DisplayName => IsNeutral ? "Neutral" : ResxCultures.DisplayName(Culture);
}

/// <summary>
/// A neutral .resx and the culture files beside it that the resource manager falls back from, such as
/// <c>Strings.resx</c>, <c>Strings.fr.resx</c> and <c>Strings.de-DE.resx</c>.
/// </summary>
public sealed record ResxFamily(string NeutralPath, IReadOnlyList<ResxCultureFile> Cultures)
{
    /// <summary>The base name: <c>Strings</c> for <c>Strings.de-DE.resx</c>.</summary>
    public string BaseName => System.IO.Path.GetFileNameWithoutExtension(NeutralPath);
    public string Directory => System.IO.Path.GetDirectoryName(NeutralPath) ?? "";
    /// <summary>The neutral file first, then each culture by name.</summary>
    public IEnumerable<ResxCultureFile> Files => Cultures.Prepend(new ResxCultureFile("", NeutralPath));
    public string PathFor(string culture) => System.IO.Path.Combine(Directory, culture.Length == 0 ? BaseName + ".resx" : $"{BaseName}.{culture}.resx");
    /// <summary>The sibling <c>Strings.Designer.cs</c> a strongly typed class is generated into.</summary>
    public string DesignerPath => System.IO.Path.Combine(Directory, BaseName + ".Designer.cs");

    /// <summary>
    /// The neutral file and culture of <paramref name="path"/>: <c>Strings.fr.resx</c> is <c>Strings.resx</c> in French. A suffix
    /// that is not a known culture, as in <c>Form1.Designer.resx</c>, is part of the base name.
    /// </summary>
    public static (string NeutralPath, string Culture) Split(string path)
    {
        var directory = System.IO.Path.GetDirectoryName(path) ?? "";
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        int dot = name.LastIndexOf('.');
        if (dot > 0 && ResxCultures.IsCulture(name[(dot + 1)..]))
            return (System.IO.Path.Combine(directory, name[..dot] + ".resx"), ResxCultures.Normalize(name[(dot + 1)..]));
        return (System.IO.Path.GetFullPath(path), "");
    }

    /// <summary>
    /// The family <paramref name="path"/> belongs to, from the names of the files beside it. <paramref name="files"/> lists the
    /// folder for tests; by default it is read from disk. A family whose neutral file is missing still lists its cultures.
    /// </summary>
    public static ResxFamily Discover(string path, IEnumerable<string>? files = null)
    {
        var (neutral, _) = Split(System.IO.Path.GetFullPath(path));
        var directory = System.IO.Path.GetDirectoryName(neutral) ?? "";
        var baseName = System.IO.Path.GetFileNameWithoutExtension(neutral);
        files ??= System.IO.Directory.Exists(directory) ? System.IO.Directory.EnumerateFiles(directory, baseName + ".*.resx") : [];
        var cultures = new List<ResxCultureFile>();
        foreach (var file in files)
        {
            var name = System.IO.Path.GetFileName(file);
            if (!name.EndsWith(".resx", StringComparison.OrdinalIgnoreCase) || !name.StartsWith(baseName + ".", StringComparison.OrdinalIgnoreCase)
                || name.Length <= baseName.Length + ".x.resx".Length - 1) continue;
            var culture = name[(baseName.Length + 1)..^5];
            if (culture.Contains('.') || !ResxCultures.IsCulture(culture)) continue;
            cultures.Add(new(ResxCultures.Normalize(culture), System.IO.Path.Combine(directory, name)));
        }
        cultures.Sort((a, b) => string.Compare(a.Culture, b.Culture, StringComparison.OrdinalIgnoreCase));
        return new(neutral, cultures);
    }
}

/// <summary>The cultures a .resx file name can carry, as .NET knows them.</summary>
public static class ResxCultures
{
    private static readonly Lazy<IReadOnlyList<CultureInfo>> All = new(() =>
        CultureInfo.GetCultures(CultureTypes.AllCultures).Where(culture => culture.Name.Length != 0).OrderBy(culture => culture.Name, StringComparer.OrdinalIgnoreCase).ToArray());

    /// <summary>Every named culture, sorted by name, for the Add language list.</summary>
    public static IReadOnlyList<CultureInfo> Known => All.Value;

    public static bool IsCulture(string name)
    {
        if (name.Length is 0 or > 85) return false;
        try
        {
            return CultureInfo.GetCultureInfo(name, predefinedOnly: true).Name.Length != 0;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The culture's own spelling of its name, <c>de-DE</c> for <c>de-de</c>.</summary>
    public static string Normalize(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(name, predefinedOnly: true).Name;
        }
        catch (CultureNotFoundException)
        {
            return name;
        }
    }

    public static string DisplayName(string name)
    {
        try
        {
            return $"{CultureInfo.GetCultureInfo(name).EnglishName} ({name})";
        }
        catch (CultureNotFoundException)
        {
            return name;
        }
    }
}
