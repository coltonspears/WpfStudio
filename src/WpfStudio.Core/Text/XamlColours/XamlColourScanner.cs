using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.XamlColours;

/// <summary>
/// A colour value found in XAML. A literal has <see cref="Literal"/>; a resource reference has <see cref="ResourceKey"/> and the span of
/// the key. <see cref="IsColorTyped"/> says the property takes a <c>Color</c> rather than a brush, so a replacement resource must be
/// a <c>Color</c> too; <see cref="IsAttribute"/> says a markup extension may replace the value (element content cannot hold one).
/// </summary>
public sealed record XamlColourToken(int Start, int Length, string Text, XamlColourLiteral? Literal, string? ResourceKey = null, int KeyStart = -1,
    bool IsDynamic = false, bool IsColorTyped = false, bool IsAttribute = true)
{
    public int End => Start + Length;
}

/// <summary>
/// Finds the colours in XAML text: literals in properties that take a brush or a colour, and StaticResource or DynamicResource
/// references there. Property types come from the property's name (…Brush, Background, Foreground, Fill, Stroke, …Color,
/// OpacityMask), which needs no language service and so works while typing and offline. Comments and CDATA are skipped.
/// </summary>
public static partial class XamlColourScanner
{
    /// <summary>Files longer than this get no colour tokens at all: scanning is cheap, but not free on every pause in typing.</summary>
    public const int MaximumLength = 1024 * 1024;

    [GeneratedRegex(@"^\{\s*(StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?([^{}\s,=]+)\s*\}$", RegexOptions.CultureInvariant)]
    private static partial Regex ResourcePattern();

    /// <summary>The colour tokens overlapping [<paramref name="from"/>, <paramref name="to"/>), in text order.</summary>
    public static IReadOnlyList<XamlColourToken> Scan(string text, int from, int to, CancellationToken token = default)
    {
        if (text.Length > MaximumLength || from >= to) return [];
        var tokens = new List<XamlColourToken>();
        foreach (var site in XamlColourValueSites.Find(text, Math.Max(0, from), to, token))
            if (TokenFor(text, site) is { } found) tokens.Add(found);
        return tokens;
    }

    /// <summary>The colour token containing <paramref name="offset"/>, its end included.</summary>
    public static XamlColourToken? At(string text, int offset, CancellationToken token = default)
    {
        if (text.Length > MaximumLength) return null;
        return XamlColourValueSites.At(text, Math.Clamp(offset, 0, text.Length), token) is { } site ? TokenFor(text, site) : null;
    }

    /// <summary>Whether a property of this name takes a brush or a colour.</summary>
    public static bool IsColourProperty(string localName) =>
        localName.EndsWith("Brush", StringComparison.Ordinal) || localName.EndsWith("Background", StringComparison.Ordinal)
        || localName.EndsWith("Foreground", StringComparison.Ordinal) || localName.EndsWith("Fill", StringComparison.Ordinal)
        || localName.EndsWith("Stroke", StringComparison.Ordinal) || localName.EndsWith("Color", StringComparison.Ordinal)
        || localName == "OpacityMask";

    /// <summary>The key of <c>{StaticResource Key}</c> or <c>{DynamicResource Key}</c>, with where the key starts in <paramref name="value"/>.</summary>
    public static (string Key, int KeyIndex, bool IsDynamic)? ResourceReference(string value)
    {
        var match = ResourcePattern().Match(value);
        return match.Success ? (match.Groups[2].Value, match.Groups[2].Index, match.Groups[1].Value == "DynamicResource") : null;
    }

    /// <summary>
    /// Whether <paramref name="key"/> can be written in <c>{StaticResource key}</c> as is: a key with white space, a brace, a comma or
    /// an equals sign would need quoting in the markup extension, so such keys are not offered at all.
    /// </summary>
    public static bool IsWritableKey(string key) => key.Length > 0 && !key.Any(c => char.IsWhiteSpace(c) || c is '{' or '}' or ',' or '=');

    /// <summary>
    /// The reference to write into an attribute for <paramref name="key"/> (as the index holds it, decoded): DynamicResource where
    /// <paramref name="documentText"/> uses that more for the key, and the key escaped for XML in either quote. Null for a key that
    /// <see cref="IsWritableKey"/> refuses.
    /// </summary>
    public static string? ResourceReferenceText(string key, string documentText)
    {
        if (!IsWritableKey(key)) return null;
        string escaped = System.Security.SecurityElement.Escape(key);
        return (PrefersDynamic(documentText, escaped) ? "{DynamicResource " : "{StaticResource ") + escaped + "}";
    }

    /// <summary>Whether <paramref name="text"/> refers to <paramref name="key"/> with DynamicResource more often than with StaticResource.</summary>
    public static bool PrefersDynamic(string text, string key)
    {
        int dynamic = 0, @static = 0;
        foreach (Match match in Regex.Matches(text, @"\{\s*(StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?" + Regex.Escape(key) + @"\s*\}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            if (match.Groups[1].Value == "DynamicResource") dynamic++; else @static++;
        return dynamic > @static;
    }

    private static XamlColourToken? TokenFor(string text, XamlValueSite site)
    {
        string value = text.Substring(site.Start, site.Length);
        if (site.Kind == XamlValueSiteKind.Content)
        {
            // <Color>#FF0000</Color> and property elements such as <Border.Background>Red</Border.Background>.
            bool isColorElement = site.Element.Length > 0 && XamlValueSite.Local(site.Element) == "Color" && !site.Element.Contains('.');
            bool isPropertyElement = site.Element.Contains('.') && IsColourProperty(site.LocalElement);
            if (!isColorElement && !isPropertyElement) return null;
            return XamlColourFormat.TryParse(value, out var content)
                ? new(site.Start, site.Length, value, content, IsColorTyped: isColorElement || site.LocalElement.EndsWith("Color", StringComparison.Ordinal), IsAttribute: false)
                : null;
        }
        string property = site.LocalProperty;
        if (!IsColourProperty(property) || site.Property.StartsWith("x:", StringComparison.Ordinal)) return null;
        bool colorTyped = property.EndsWith("Color", StringComparison.Ordinal);
        if (value.StartsWith('{'))
        {
            if (value.StartsWith("{}", StringComparison.Ordinal)) return null; // An escaped literal brace: text, not markup.
            // Bindings and other markup extensions have no colour of their own.
            return ResourceReference(value) is { } reference
                ? new(site.Start, site.Length, value, null, reference.Key, site.Start + reference.KeyIndex, reference.IsDynamic, colorTyped) : null;
        }
        return XamlColourFormat.TryParse(value, out var literal) ? new(site.Start, site.Length, value, literal, IsColorTyped: colorTyped) : null;
    }
}
