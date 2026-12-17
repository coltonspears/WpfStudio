namespace WpfStudio.Core.Text.XamlColours;

/// <summary>Path markup found in XAML: its span and text.</summary>
public sealed record XamlGeometrySpan(int Start, int Length, string Text);

/// <summary>
/// Finds the path markup under a position: a <c>Data</c> attribute (as on <c>Path</c>, or a setter of Data), <c>Figures</c> on a
/// <c>PathGeometry</c>, and the text of a <c>StreamGeometry</c> or <c>Geometry</c> element. Markup extensions are not path markup.
/// </summary>
public static class XamlGeometryText
{
    /// <summary>Longer markup is not previewed: drawing it would not help a reader, and parsing it on every hover is wasted.</summary>
    public const int MaximumLength = 64 * 1024;

    public static XamlGeometrySpan? At(string text, int offset, CancellationToken token = default)
    {
        if (text.Length > XamlColourScanner.MaximumLength || XamlColourValueSites.At(text, Math.Clamp(offset, 0, text.Length), token) is not { } site) return null;
        bool isGeometry = site.Kind == XamlValueSiteKind.Attribute
            ? site.LocalProperty == "Data" || site.LocalProperty == "Figures" && site.LocalElement == "PathGeometry"
            : site.LocalElement is "StreamGeometry" or "Geometry" && !site.Element.Contains('.');
        if (!isGeometry || site.Length > MaximumLength) return null;
        string value = text.Substring(site.Start, site.Length);
        return value.StartsWith('{') ? null : new(site.Start, site.Length, value);
    }
}
