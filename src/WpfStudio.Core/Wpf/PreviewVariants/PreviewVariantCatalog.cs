using System.Globalization;
using System.Text.Json.Serialization;
using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Wpf.PreviewVariants;

/// <summary>What can vary across the columns or down the rows of WPF › Preview variants…; Nothing keeps one column or one row.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PreviewVariantDimension>))]
public enum PreviewVariantDimension { Nothing, Size, Culture, Flow, Theme, Scale }

/// <summary>
/// One value a dimension can take. <paramref name="Key"/> is what is remembered between sessions, <paramref name="Label"/> what
/// the form lists and <paramref name="Caption"/> the short form a tile's caption uses. A theme's <paramref name="Path"/> is
/// its file.
/// </summary>
public sealed record PreviewVariantValue(PreviewVariantDimension Dimension, string Key, string Label, string Caption, string? Path = null);

/// <summary>A culture the variants offer, and whether the project has resources for it.</summary>
public sealed record PreviewVariantCulture(string Name, bool FromProject);

/// <summary>A resource dictionary in the project that looks like a theme. <paramref name="RelativePath"/> uses forward slashes.</summary>
public sealed record PreviewVariantTheme(string Path, string RelativePath);

/// <summary>
/// Every value of every dimension the form offers for one view: fixed sizes, flow directions and scales, and the cultures and
/// themes found in its project. Keys that are not here are dropped from remembered choices.
/// </summary>
public sealed class PreviewVariantCatalog
{
    public const string DesignSize = "design", CustomSize = "custom";
    public const string FlowFromCulture = "culture", LeftToRight = "ltr", RightToLeft = "rtl";
    public const string AsTheApp = "app", HighContrast = "hc";

    /// <summary>The five dimensions, in the order the form lists them and a caption names them.</summary>
    public static IReadOnlyList<PreviewVariantDimension> Dimensions { get; } =
        [PreviewVariantDimension.Size, PreviewVariantDimension.Culture, PreviewVariantDimension.Flow, PreviewVariantDimension.Theme, PreviewVariantDimension.Scale];

    private static readonly (int Width, int Height)[] SizePresets = [(1920, 1080), (1366, 768), (1280, 720), (800, 600), (420, 800)];
    private static readonly double[] ScaleSteps = [1, 1.25, 1.5, 2];

    private PreviewVariantCatalog(IReadOnlyList<PreviewVariantValue> cultures, IReadOnlyList<PreviewVariantValue> themes)
    {
        Cultures = cultures;
        Themes = themes;
    }

    public IReadOnlyList<PreviewVariantValue> Sizes { get; } =
    [
        new(PreviewVariantDimension.Size, DesignSize, "Design size", "Design size"),
        .. SizePresets.Select(size => new PreviewVariantValue(PreviewVariantDimension.Size, SizeKey(size.Width, size.Height),
            size == (420, 800) ? $"{size.Width} × {size.Height} (narrow)" : $"{size.Width} × {size.Height}", $"{size.Width}×{size.Height}")),
        new(PreviewVariantDimension.Size, CustomSize, "Custom", "Custom"),
    ];

    public IReadOnlyList<PreviewVariantValue> Cultures { get; }

    public IReadOnlyList<PreviewVariantValue> Flows { get; } =
    [
        new(PreviewVariantDimension.Flow, FlowFromCulture, "From culture", "Flow from culture"),
        new(PreviewVariantDimension.Flow, LeftToRight, "Left to right", "Left to right"),
        new(PreviewVariantDimension.Flow, RightToLeft, "Right to left", "Right to left"),
    ];

    public IReadOnlyList<PreviewVariantValue> Themes { get; }

    public IReadOnlyList<PreviewVariantValue> Scales { get; } =
        [.. ScaleSteps.Select(scale => new PreviewVariantValue(PreviewVariantDimension.Scale, scale.ToString(CultureInfo.InvariantCulture), Percent(scale), Percent(scale)))];

    public IReadOnlyList<PreviewVariantValue> ValuesOf(PreviewVariantDimension dimension) => dimension switch
    {
        PreviewVariantDimension.Size => Sizes,
        PreviewVariantDimension.Culture => Cultures,
        PreviewVariantDimension.Flow => Flows,
        PreviewVariantDimension.Theme => Themes,
        PreviewVariantDimension.Scale => Scales,
        _ => [],
    };

    public PreviewVariantValue? Find(PreviewVariantDimension dimension, string? key) =>
        key is null ? null : ValuesOf(dimension).FirstOrDefault(value => string.Equals(value.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The value a dimension keeps when it does not vary and nothing was chosen: the view as designed, in US English.</summary>
    public string DefaultKey(PreviewVariantDimension dimension) => dimension switch
    {
        PreviewVariantDimension.Size => DesignSize,
        PreviewVariantDimension.Culture => Cultures.Any(value => value.Key == "en-US") ? "en-US" : Cultures.FirstOrDefault()?.Key ?? "en-US",
        PreviewVariantDimension.Flow => FlowFromCulture,
        PreviewVariantDimension.Theme => AsTheApp,
        PreviewVariantDimension.Scale => "1",
        _ => "",
    };

    /// <summary>What is ticked when a dimension first varies: a few values that tell the most, never more than four.</summary>
    public IReadOnlyList<string> DefaultTicked(PreviewVariantDimension dimension) => dimension switch
    {
        PreviewVariantDimension.Size => [DesignSize, SizeKey(1366, 768), SizeKey(420, 800)],
        PreviewVariantDimension.Culture => [.. Cultures.OrderBy(value => value.Key == "en-US" ? 0 : 1).Take(4).Select(value => value.Key)],
        PreviewVariantDimension.Flow => [LeftToRight, RightToLeft],
        PreviewVariantDimension.Theme => [.. Themes.Where(value => value.Key != HighContrast).Take(4).Select(value => value.Key)],
        PreviewVariantDimension.Scale => ["1", "1.5", "2"],
        _ => [],
    };

    /// <summary>
    /// The catalog for a view whose project has <paramref name="cultures"/> and <paramref name="themes"/>. The project's cultures
    /// come first, then those always offered; themes follow "As the app", and "Windows high contrast" ends the list.
    /// </summary>
    public static PreviewVariantCatalog Create(IEnumerable<PreviewVariantCulture> cultures, IEnumerable<PreviewVariantTheme> themes)
    {
        var cultureValues = new List<PreviewVariantValue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in cultures.OrderBy(culture => culture.FromProject ? 0 : 1).ThenBy(culture => culture.FromProject ? culture.Name : "", StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(culture.Name) || !seen.Add(culture.Name)) continue;
            string english = EnglishName(culture.Name);
            cultureValues.Add(new(PreviewVariantDimension.Culture, culture.Name, english.Length == 0 ? culture.Name : $"{culture.Name} · {english}", culture.Name));
        }
        foreach (string name in PreviewVariantDiscovery.AlwaysOffered)
            if (seen.Add(name)) cultureValues.Add(new(PreviewVariantDimension.Culture, name, $"{name} · {EnglishName(name)}", name));

        var themeList = themes.DistinctBy(theme => theme.RelativePath, StringComparer.OrdinalIgnoreCase).OrderBy(theme => theme.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        // A theme is known by its file name, or by its folder too where two share a name.
        var repeated = themeList.GroupBy(theme => System.IO.Path.GetFileNameWithoutExtension(theme.RelativePath), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var themeValues = new List<PreviewVariantValue> { new(PreviewVariantDimension.Theme, AsTheApp, "As the app", "As the app") };
        foreach (var theme in themeList)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(theme.RelativePath);
            string caption = repeated.Contains(stem) ? theme.RelativePath[..^System.IO.Path.GetExtension(theme.RelativePath).Length] : stem;
            themeValues.Add(new(PreviewVariantDimension.Theme, theme.RelativePath, $"{stem} ({theme.RelativePath})", caption, theme.Path));
        }
        themeValues.Add(new(PreviewVariantDimension.Theme, HighContrast, "Windows high contrast (system colours)", "High contrast"));
        return new(cultureValues, themeValues);
    }

    public static string SizeKey(double width, double height) => FormattableString.Invariant($"{width}x{height}");

    /// <summary>The width and height a size key names, or null for the design size and for a key that names none.</summary>
    public static (double Width, double Height)? ParseSize(string key)
    {
        int separator = key.IndexOf('x', StringComparison.OrdinalIgnoreCase);
        return separator > 0 && double.TryParse(key[..separator], NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
            && double.TryParse(key[(separator + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double height) ? (width, height) : null;
    }

    public static string Percent(double scale) => (scale * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    private static string EnglishName(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(name).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return "";
        }
    }

    /// <summary>Whether <paramref name="name"/> is a culture .NET knows by that name, as a .resx file name or a satellite folder would carry it.</summary>
    public static bool IsCultureName(string name) => ResxCultures.IsCulture(name);
}
