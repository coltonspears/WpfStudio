using System.Globalization;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.Core.Wpf.PreviewVariants;

/// <summary>
/// One dimension's choices: the value it keeps while it does not vary, and the values ticked for when it does. Keys are the
/// catalog's (<see cref="PreviewVariantValue.Key"/>).
/// </summary>
public sealed record PreviewVariantAxis(PreviewVariantDimension Dimension, string Fixed, IReadOnlyList<string> Ticked);

/// <summary>
/// The variants window's choices, remembered per solution: what varies across and down, and each dimension's fixed and ticked
/// values. <paramref name="CustomWidth"/> and <paramref name="CustomHeight"/> are the Custom size.
/// </summary>
public sealed record PreviewVariantChoices(PreviewVariantDimension Across, PreviewVariantDimension Down, IReadOnlyList<PreviewVariantAxis> Axes,
    double CustomWidth = 1024, double CustomHeight = 768)
{
    public const double MinimumSize = 32, MaximumSize = 4096;

    /// <summary>The first time: the view in the four cultures always offered, side by side.</summary>
    public static PreviewVariantChoices Initial { get; } = new(PreviewVariantDimension.Culture, PreviewVariantDimension.Nothing, []);

    public PreviewVariantAxis? AxisOf(PreviewVariantDimension dimension) => Axes.FirstOrDefault(axis => axis.Dimension == dimension);

    public bool Varies(PreviewVariantDimension dimension) => dimension != PreviewVariantDimension.Nothing && (Across == dimension || Down == dimension);

    /// <summary>
    /// The same choices with only what <paramref name="catalog"/> offers: a remembered theme or culture the project no longer
    /// has is dropped, every dimension gets an axis, a fixed value that is gone goes back to the default, ticked values follow
    /// the catalog's order, a dimension never chosen before, or whose ticked values are all gone, gets the default ticks, and
    /// the custom size is kept within what the preview can draw. Values the user unticked stay unticked.
    /// </summary>
    public PreviewVariantChoices Normalize(PreviewVariantCatalog catalog)
    {
        var across = Enum.IsDefined(Across) ? Across : PreviewVariantDimension.Culture;
        var down = Enum.IsDefined(Down) && Down != across ? Down : PreviewVariantDimension.Nothing;
        var axes = new List<PreviewVariantAxis>();
        foreach (var dimension in PreviewVariantCatalog.Dimensions)
        {
            var axis = AxisOf(dimension);
            var values = catalog.ValuesOf(dimension);
            string fixedKey = catalog.Find(dimension, axis?.Fixed)?.Key ?? catalog.DefaultKey(dimension);
            var ticked = axis?.Ticked ?? [];
            IReadOnlyList<string> kept = Known(values, ticked);
            if (axis is null || kept.Count == 0 && ticked.Count > 0) kept = Known(values, catalog.DefaultTicked(dimension));
            axes.Add(new(dimension, fixedKey, kept));
        }
        return new(across, down, axes, Clamp(CustomWidth, 1024), Clamp(CustomHeight, 768));
    }

    private static IReadOnlyList<string> Known(IReadOnlyList<PreviewVariantValue> values, IReadOnlyList<string> keys) =>
        [.. values.Where(value => keys.Contains(value.Key, StringComparer.OrdinalIgnoreCase)).Select(value => value.Key)];

    private static double Clamp(double value, double fallback) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, MinimumSize, MaximumSize)) : fallback;
}

/// <summary>
/// One tile of the grid: where it goes, its caption ("de-DE · Dark · 150%") and the file name it is saved under, and the
/// setting it is rendered in. <paramref name="Width"/> and <paramref name="Height"/> are null for the view's own design size.
/// </summary>
public sealed record PreviewVariantTile(int Row, int Column, string Caption, string FileName, double? Width, double? Height,
    string Culture, PreviewVariantFlow Flow, string Theme, string? ThemePath, bool HighContrast, double Scale)
{
    /// <summary>What the preview host is asked to apply; the theme's text is read by the caller, from the editor or the file.</summary>
    public PreviewVariantSettings ToSettings(string? themeText) => new(Culture, Flow, ThemePath, ThemePath is null ? null : themeText, HighContrast, Scale);
}

/// <summary>
/// The tiles the choices make: every value ticked across, for every value ticked down, row by row. At most
/// <see cref="MaximumTiles"/>; above that the plan has no tiles and says why, so the form can disable Render.
/// </summary>
public sealed record PreviewVariantPlan(IReadOnlyList<PreviewVariantTile> Tiles, int Columns, int Rows, string Summary, string? Problem)
{
    public const int MaximumTiles = 12;

    public int Count => Columns * Rows;
    public bool CanRender => Problem is null && Tiles.Count > 0;

    public static PreviewVariantPlan Create(PreviewVariantCatalog catalog, PreviewVariantChoices choices, string viewName)
    {
        choices = choices.Normalize(catalog);
        var across = Values(catalog, choices, choices.Across);
        var down = Values(catalog, choices, choices.Down);
        int columns = across.Count, rows = down.Count;
        if (columns == 0 || rows == 0)
        {
            string name = Name(columns == 0 ? choices.Across : choices.Down);
            return new([], columns, rows, "No tiles", $"Tick at least one {name} to render.");
        }
        int count = columns * rows;
        string summary = count == 1 ? "1 tile" : rows == 1 ? $"{count} tiles across" : columns == 1 ? $"{count} tiles down" : $"{count} tiles: {columns} across, {rows} down";
        if (count > MaximumTiles) return new([], columns, rows, summary, $"{count} tiles is more than {MaximumTiles}. Untick some values to render.");

        string stem = Path.GetFileNameWithoutExtension(viewName);
        var tiles = new List<PreviewVariantTile>(count);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                var pick = new Dictionary<PreviewVariantDimension, PreviewVariantValue>();
                foreach (var dimension in PreviewVariantCatalog.Dimensions)
                    pick[dimension] = dimension == choices.Across ? across[column]! : dimension == choices.Down ? down[row]!
                        : catalog.Find(dimension, choices.AxisOf(dimension)!.Fixed)!;
                tiles.Add(Tile(row, column, pick, choices, stem, names));
            }
        return new(tiles, columns, rows, summary, null);
    }

    /// <summary>The values a side shows: those ticked when its dimension varies, or the one Nothing stands for.</summary>
    private static IReadOnlyList<PreviewVariantValue?> Values(PreviewVariantCatalog catalog, PreviewVariantChoices choices, PreviewVariantDimension dimension) =>
        dimension == PreviewVariantDimension.Nothing ? [null]
            : [.. choices.AxisOf(dimension)!.Ticked.Select(key => catalog.Find(dimension, key)).Where(value => value is not null)];

    private static PreviewVariantTile Tile(int row, int column, Dictionary<PreviewVariantDimension, PreviewVariantValue> pick, PreviewVariantChoices choices,
        string stem, HashSet<string> names)
    {
        var size = pick[PreviewVariantDimension.Size];
        (double Width, double Height)? dimensions = size.Key == PreviewVariantCatalog.CustomSize ? (choices.CustomWidth, choices.CustomHeight)
            : size.Key == PreviewVariantCatalog.DesignSize ? null : PreviewVariantCatalog.ParseSize(size.Key);
        var theme = pick[PreviewVariantDimension.Theme];
        var flow = pick[PreviewVariantDimension.Flow].Key switch
        {
            PreviewVariantCatalog.LeftToRight => PreviewVariantFlow.LeftToRight,
            PreviewVariantCatalog.RightToLeft => PreviewVariantFlow.RightToLeft,
            _ => PreviewVariantFlow.FromCulture,
        };
        double scale = double.Parse(pick[PreviewVariantDimension.Scale].Key, CultureInfo.InvariantCulture);

        // A caption names what varies and what differs from the view as designed; the culture always, as a view always has one.
        var parts = new List<string>();
        foreach (var dimension in PreviewVariantCatalog.Dimensions)
        {
            var value = pick[dimension];
            bool shown = choices.Varies(dimension) || dimension == PreviewVariantDimension.Culture || dimension switch
            {
                PreviewVariantDimension.Size => value.Key != PreviewVariantCatalog.DesignSize,
                PreviewVariantDimension.Flow => value.Key != PreviewVariantCatalog.FlowFromCulture,
                PreviewVariantDimension.Theme => value.Key != PreviewVariantCatalog.AsTheApp,
                PreviewVariantDimension.Scale => scale != 1,
                _ => false,
            };
            if (!shown) continue;
            parts.Add(dimension == PreviewVariantDimension.Size && size.Key == PreviewVariantCatalog.CustomSize
                ? FormattableString.Invariant($"{choices.CustomWidth}×{choices.CustomHeight}") : value.Caption);
        }
        string caption = string.Join(" · ", parts);
        return new(row, column, caption, FileName(stem, caption, names), dimensions?.Width, dimensions?.Height,
            pick[PreviewVariantDimension.Culture].Key, flow, theme.Key, theme.Path, theme.Key == PreviewVariantCatalog.HighContrast, scale);
    }

    /// <summary>
    /// "MainView - de-DE - Dark - 150%.png": the view's name and the caption, safe as a Windows file name, and different in more
    /// than letter case from every name already in <paramref name="names"/>, which it is added to.
    /// </summary>
    public static string FileName(string viewStem, string caption, ISet<string> names)
    {
        string text = (viewStem.Length == 0 ? "" : viewStem + " - ") + caption.Replace(" · ", " - ", StringComparison.Ordinal).Replace('×', 'x');
        string safe = SnapshotNaming.Safe(text, out _);
        string name = safe + ".png";
        for (int number = 2; !names.Add(name); number++) name = $"{safe} ({number}).png";
        return name;
    }

    private static string Name(PreviewVariantDimension dimension) => dimension switch
    {
        PreviewVariantDimension.Size => "size",
        PreviewVariantDimension.Culture => "culture",
        PreviewVariantDimension.Flow => "flow direction",
        PreviewVariantDimension.Theme => "theme",
        PreviewVariantDimension.Scale => "scale",
        _ => "value",
    };
}
