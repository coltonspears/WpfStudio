namespace WpfStudio.Core.Wpf;

/// <summary>
/// The values a property's type is known to take, for the value editors of the designer and of live inspection. The process
/// that owns the type reports an enumeration's names, since only it knows the project's own enumerations. The types below
/// are WPF's, the same in every process, so their values are kept here and not sent with every inspected property.
/// Everything offered is text the editors' conversion accepts as it stands; other text can still be typed.
/// </summary>
public static class PropertyValueChoices
{
    private static readonly string[] Booleans = ["True", "False"];

    /// <summary>The colours <c>System.Windows.Media.Colors</c> names, which is what a colour or a solid brush is converted from.</summary>
    public static IReadOnlyList<string> ColorNames { get; } =
    [
        "AliceBlue", "AntiqueWhite", "Aqua", "Aquamarine", "Azure", "Beige", "Bisque", "Black", "BlanchedAlmond", "Blue", "BlueViolet", "Brown",
        "BurlyWood", "CadetBlue", "Chartreuse", "Chocolate", "Coral", "CornflowerBlue", "Cornsilk", "Crimson", "Cyan", "DarkBlue", "DarkCyan",
        "DarkGoldenrod", "DarkGray", "DarkGreen", "DarkKhaki", "DarkMagenta", "DarkOliveGreen", "DarkOrange", "DarkOrchid", "DarkRed", "DarkSalmon",
        "DarkSeaGreen", "DarkSlateBlue", "DarkSlateGray", "DarkTurquoise", "DarkViolet", "DeepPink", "DeepSkyBlue", "DimGray", "DodgerBlue",
        "Firebrick", "FloralWhite", "ForestGreen", "Fuchsia", "Gainsboro", "GhostWhite", "Gold", "Goldenrod", "Gray", "Green", "GreenYellow",
        "Honeydew", "HotPink", "IndianRed", "Indigo", "Ivory", "Khaki", "Lavender", "LavenderBlush", "LawnGreen", "LemonChiffon", "LightBlue",
        "LightCoral", "LightCyan", "LightGoldenrodYellow", "LightGray", "LightGreen", "LightPink", "LightSalmon", "LightSeaGreen", "LightSkyBlue",
        "LightSlateGray", "LightSteelBlue", "LightYellow", "Lime", "LimeGreen", "Linen", "Magenta", "Maroon", "MediumAquamarine", "MediumBlue",
        "MediumOrchid", "MediumPurple", "MediumSeaGreen", "MediumSlateBlue", "MediumSpringGreen", "MediumTurquoise", "MediumVioletRed",
        "MidnightBlue", "MintCream", "MistyRose", "Moccasin", "NavajoWhite", "Navy", "OldLace", "Olive", "OliveDrab", "Orange", "OrangeRed",
        "Orchid", "PaleGoldenrod", "PaleGreen", "PaleTurquoise", "PaleVioletRed", "PapayaWhip", "PeachPuff", "Peru", "Pink", "Plum", "PowderBlue",
        "Purple", "Red", "RosyBrown", "RoyalBlue", "SaddleBrown", "Salmon", "SandyBrown", "SeaGreen", "SeaShell", "Sienna", "Silver", "SkyBlue",
        "SlateBlue", "SlateGray", "Snow", "SpringGreen", "SteelBlue", "Tan", "Teal", "Thistle", "Tomato", "Transparent", "Turquoise", "Violet",
        "Wheat", "White", "WhiteSmoke", "Yellow", "YellowGreen"
    ];

    private static readonly Dictionary<string, IReadOnlyList<string>> KnownTypes = new(StringComparer.Ordinal)
    {
        ["System.Boolean"] = Booleans,
        ["System.Windows.Media.Brush"] = ColorNames,
        ["System.Windows.Media.Color"] = ColorNames,
        // Lightest to heaviest and narrowest to widest, as the font dialogs list them, without the second names WPF also reads.
        ["System.Windows.FontWeight"] = ["Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black", "ExtraBlack"],
        ["System.Windows.FontStyle"] = ["Normal", "Italic", "Oblique"],
        ["System.Windows.FontStretch"] = ["UltraCondensed", "ExtraCondensed", "Condensed", "SemiCondensed", "Normal", "SemiExpanded", "Expanded", "ExtraExpanded", "UltraExpanded"],
        ["System.Windows.GridLength"] = ["Auto", "*"],
    };

    /// <summary>
    /// The values to offer for a property of the type with this full name. <paramref name="reported"/> is what the
    /// inspected process listed for the type, which wins over this table. Empty when the type's values are not a known set.
    /// </summary>
    public static IReadOnlyList<string> For(string? typeName, IReadOnlyList<string>? reported = null)
    {
        if (reported is { Count: > 0 }) return reported;
        return typeName is { Length: > 0 } && KnownTypes.TryGetValue(ValueTypeName(typeName), out var values) ? values : [];
    }

    /// <summary>True when the type's values are colours, which an editor can show beside their names.</summary>
    public static bool IsColor(string? typeName) => typeName is { Length: > 0 } && ValueTypeName(typeName) is "System.Windows.Media.Brush" or "System.Windows.Media.Color";

    /// <summary>
    /// The type a nullable holds, or the type itself. A nullable's full name carries its argument with the assembly it
    /// comes from, <c>System.Nullable`1[[System.Boolean, System.Private.CoreLib, Version=…]]</c>, and that assembly differs between .NET and .NET Framework.
    /// </summary>
    internal static string ValueTypeName(string typeName)
    {
        const string nullable = "System.Nullable`1[[";
        if (!typeName.StartsWith(nullable, StringComparison.Ordinal)) return typeName;
        int end = typeName.IndexOfAny([',', ']'], nullable.Length);
        return end < 0 ? typeName : typeName[nullable.Length..end].Trim();
    }
}
