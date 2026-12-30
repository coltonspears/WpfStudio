using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Reads the installed fonts. WPF lists one family for all the weights and widths of a font, where Windows lists "Cascadia Mono Light"
/// and "Bahnschrift Condensed" beside it. The weights are a choice of their own here, and the widths are listed as fonts.
/// </summary>
internal static class InstalledFonts
{
    /// <summary>
    /// Reads every installed font. It opens each of their files, which takes a moment.
    /// </summary>
    public static FontListing Read()
    {
        var language = XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag);
        var choices = new List<FontChoice>();
        var byName = new Dictionary<string, FontChoice>(StringComparer.OrdinalIgnoreCase);

        foreach (var family in Fonts.SystemFontFamilies)
        {
            var faces = UprightFaces(family);
            var name = family.FamilyNames.TryGetValue(language, out var localized) ? localized : family.Source;
            var width = WidthOf(faces);

            var choice = new FontChoice(name, width, WeightsOf(faces, FontStretches.Normal));
            choices.Add(choice);

            foreach (var known in family.FamilyNames.Values.Append(family.Source).Append(name))
            {
                byName[known] = choice;
            }

            choices.AddRange(OtherWidths(name, faces, width));
            AddFaceNames(faces, width, byName);
        }

        var listed = choices
            .DistinctBy(choice => choice.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(choice => choice.Width)
            .ThenBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        foreach (var choice in listed)
        {
            byName.TryAdd(choice.Name, choice);
        }

        return new FontListing(listed, byName);
    }

    private static List<Typeface> UprightFaces(FontFamily family)
    {
        try
        {
            return [.. family.GetTypefaces().Where(face => face.Style == FontStyles.Normal)];
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return [];
        }
    }

    // A font that comes in one width only, whatever that is called, is listed once.
    private static IReadOnlyList<int> WeightsOf(List<Typeface> faces, FontStretch stretch)
    {
        var ofWidth = faces.Where(face => face.Stretch == stretch).ToList();

        return
        [
            .. (ofWidth.Count > 0 ? ofWidth : faces)
                .Select(face => face.Weight.ToOpenTypeWeight())
                .Distinct()
                .Order(),
        ];
    }

    /// <summary>
    /// The condensed and expanded faces. WPF finds each by its full name only, so each weight of them is a font of its own.
    /// </summary>
    private static IEnumerable<FontChoice> OtherWidths(string family, List<Typeface> faces, FontWidth width)
    {
        if (faces.All(face => face.Stretch != FontStretches.Normal))
        {
            yield break;
        }

        foreach (var face in faces.Where(face => face.Stretch != FontStretches.Normal && !face.IsBoldSimulated))
        {
            var name = $"{family} {face.FaceNames.Values.FirstOrDefault()}";

            if (IsFoundAs(name, face))
            {
                yield return new FontChoice(name, width, [face.Weight.ToOpenTypeWeight()]);
            }
        }
    }

    private static bool IsFoundAs(string name, Typeface face)
    {
        var typeface = new Typeface(new FontFamily(name), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        return typeface.TryGetGlyphTypeface(out var found)
            && found.Stretch == face.Stretch
            && found.Weight == face.Weight;
    }

    // "Cascadia Mono Light" can be typed or stand in a settings file. It is that one weight, whatever weight is asked of it.
    private static void AddFaceNames(List<Typeface> faces, FontWidth width, Dictionary<string, FontChoice> byName)
    {
        foreach (var face in faces.Where(face => !face.IsBoldSimulated))
        {
            if (GlyphsOf(face) is not { } glyphs)
            {
                continue;
            }

            foreach (var name in glyphs.Win32FamilyNames.Values)
            {
                byName.TryAdd(name, new FontChoice(name, width, [face.Weight.ToOpenTypeWeight()]));
            }
        }
    }

    private static FontWidth WidthOf(List<Typeface> faces)
    {
        var regular = faces.FirstOrDefault(face => face.Weight == FontWeights.Normal) ?? faces.FirstOrDefault();

        if (regular is null || GlyphsOf(regular) is not { } glyphs)
        {
            return FontWidth.Proportional;
        }

        var widths = "iW."
            .Select(character => glyphs.CharacterToGlyphMap.TryGetValue(character, out var glyph) ? glyphs.AdvanceWidths[glyph] : 0)
            .ToArray();

        return widths.Min() > 0 && widths.Max() - widths.Min() < 0.001 ? FontWidth.Fixed : FontWidth.Proportional;
    }

    private static GlyphTypeface? GlyphsOf(Typeface face)
    {
        try
        {
            return face.TryGetGlyphTypeface(out var glyphs) ? glyphs : null;
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return null;
        }
    }

    private static bool IsUnreadable(Exception exception) =>
        exception is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException;
}
