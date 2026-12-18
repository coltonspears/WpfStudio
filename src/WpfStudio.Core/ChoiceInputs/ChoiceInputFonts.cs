namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// The font family dropdowns (the editor's font in Settings, and FontFamily in the XAML property grid): the installed families
/// they offer, the value already chosen kept among them, and what is drawn when a family it names is not installed.
/// </summary>
public static class ChoiceInputFonts
{
    /// <summary>WPF's composite fonts: there on every computer WPF runs on, though Windows does not list them as installed.</summary>
    public static IReadOnlyList<string> Composite { get; } = ["Global User Interface", "Global Monospace", "Global Sans Serif", "Global Serif"];

    /// <summary>The families a FontFamily value names, in order: "JetBrains Mono, Consolas" is JetBrains Mono, then Consolas.</summary>
    public static IReadOnlyList<string> Families(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// The installed families with <paramref name="current"/> first when the list lacks it, so a saved family that has since been
    /// uninstalled, or a list with fallbacks, is still shown and can be chosen again after trying others. The list itself is
    /// returned when it already has the value, or nothing is chosen, so a binding sees no change.
    /// </summary>
    public static IReadOnlyList<string> WithCurrent(IReadOnlyList<string> installed, string? current)
    {
        var value = (current ?? "").Trim();
        if (value.Length == 0 || installed.Contains(value, StringComparer.OrdinalIgnoreCase)) return installed;
        return [value, .. installed];
    }

    /// <summary>
    /// A warning for a family the value names first that is not installed here, saying what is drawn instead: the next installed
    /// family of the list, else <paramref name="fallback"/>. Null when the first family is installed, is one of WPF's composite
    /// fonts, names a font file or resource (such as ./Fonts/#Inter), or when the installed families are not known yet.
    /// </summary>
    /// <param name="installed">Every name an installed family goes by; compared without regard to case.</param>
    /// <param name="fallback">What is drawn when no family of the list is installed, such as "Consolas" or "the default font".</param>
    public static string? MissingNote(string? value, IReadOnlyCollection<string> installed, string fallback)
    {
        if (installed.Count == 0) return null;
        var families = Families(value);
        if (families.Count == 0 || IsAvailable(families[0], installed)) return null;
        var used = families.Skip(1).FirstOrDefault(family => IsAvailable(family, installed));
        return used is null
            ? $"{families[0]} is not installed on this computer, so {fallback} is used."
            : $"{families[0]} is not installed on this computer, so {used}, the next in the list, is used.";
    }

    private static bool IsAvailable(string family, IReadOnlyCollection<string> installed) =>
        IsFontReference(family) || Composite.Contains(family, StringComparer.OrdinalIgnoreCase) || installed.Contains(family, StringComparer.OrdinalIgnoreCase);

    /// <summary>A family read from a font file or the application's resources rather than from the installed ones.</summary>
    private static bool IsFontReference(string family) =>
        family.Contains('#', StringComparison.Ordinal) || family.Contains('/', StringComparison.Ordinal) || family.Contains('\\', StringComparison.Ordinal) || family.StartsWith('{');
}
