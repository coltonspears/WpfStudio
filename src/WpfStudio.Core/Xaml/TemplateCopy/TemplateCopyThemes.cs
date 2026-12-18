namespace WpfStudio.Core.Xaml.TemplateCopy;

/// <summary>
/// A theme WPF ships, as the dictionary that holds its control styles. <paramref name="Assembly"/> is the theme assembly
/// (part of every WPF runtime); <paramref name="Resource"/> the dictionary's path inside it.
/// </summary>
public sealed record TemplateCopyTheme(string Name, string Assembly, string Resource)
{
    /// <summary>The pack URI the dictionary loads from, as a theme override in App.xaml would name it.</summary>
    public string Source => "pack://application:,,,/" + Assembly + ";component/" + Resource;
    public override string ToString() => Name;
}

/// <summary>The themes a copy can be taken from. The first is what WPF uses on Windows 10 and 11 unless an application chooses another.</summary>
public static class TemplateCopyThemes
{
    public static IReadOnlyList<TemplateCopyTheme> All { get; } =
    [
        new("Aero2 (Windows 10 and 11)", "PresentationFramework.Aero2", "themes/aero2.normalcolor.xaml"),
        new("AeroLite (Windows 8, Server)", "PresentationFramework.AeroLite", "themes/aerolite.normalcolor.xaml"),
        new("Aero (Windows 7)", "PresentationFramework.Aero", "themes/aero.normalcolor.xaml"),
        new("Luna (Windows XP)", "PresentationFramework.Luna", "themes/luna.normalcolor.xaml"),
        new("Royale (Windows XP Media Center)", "PresentationFramework.Royale", "themes/royale.normalcolor.xaml"),
        new("Classic", "PresentationFramework.Classic", "themes/classic.xaml"),
    ];

    public static TemplateCopyTheme Default => All[0];
}
