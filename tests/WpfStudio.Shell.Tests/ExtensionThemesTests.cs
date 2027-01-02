using System.Windows.Media;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Themes;
using WpfStudio.App.Services;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Color themes that extensions bring.
/// </summary>
public sealed class ExtensionThemesTests
{
    private const string Window = "Environment";
    private const string NewerWindow = "Shell";
    private const string NewerFrame = "ShellInternal";
    private const string Editor = "Text Editor Text Manager Items";

    [Fact]
    public void AThemeKeepsItsColorsAndTheRestIsMixedToFit()
    {
        var palette = ThemeTranslator.Translate(ThemeOf(
            new ThemeColor(Window, "ToolWindowBackground") { Background = 0xFF002B36 },
            new ThemeColor(Window, "ToolWindowText") { Background = 0xFFEEE8D5 },
            new ThemeColor(Editor, "Plain Text") { Background = 0xFF00212B, Foreground = 0xFFFFFFFF },
            new ThemeColor("Text Editor Language Service Items", "Keyword") { Foreground = 0xFF859900 },
            new ThemeColor("Roslyn Text Editor MEF Items", "class name") { Foreground = 0xFFB58900 }));

        Assert.Equal("Sample", palette.Name);
        Assert.False(palette.IsLight);
        Assert.Equal(Rgb(0x002B36), palette.Surface);
        Assert.Equal(Rgb(0x002B36), palette.Window);
        Assert.Equal(Rgb(0x00212B), palette.Editor);
        Assert.Equal(Rgb(0xEEE8D5), palette.Text);
        Assert.Equal(Rgb(0x859900), palette.Colors["SyntaxKeyword"]);
        Assert.Equal(Rgb(0xB58900), palette.Colors["SyntaxInterface"]);
        Assert.Equal(Palette.Dark.Colors["DangerBrush"], palette.Colors["DangerBrush"]);
        Assert.Equal(Palette.Dark.Colors.Keys, palette.Colors.Keys);
        Assert.NotEqual(Palette.Dark.Hover, palette.Hover);
        Assert.True(palette.Hover.B > palette.Hover.R, "The mixed color follows the theme's blue.");
    }

    [Fact]
    public void TextCanBeReadWhateverTheThemeSays()
    {
        var palette = ThemeTranslator.Translate(ThemeOf(
            new ThemeColor(Window, "ToolWindowBackground") { Background = 0xFF202020 },
            new ThemeColor(Window, "ToolWindowText") { Background = 0xFF000000 },
            new ThemeColor("TreeView", "SelectedItemActive") { Background = 0xFF111111 },
            new ThemeColor(Window, "CommandBarMenuItemMouseOver") { Background = 0xFFFFFF00 },
            new ThemeColor(Editor, "Plain Text") { Background = 0xFFFDF6E3, Foreground = 0xFF111111 }));

        Assert.True(palette.IsLight);
        foreach (var behind in new[] { palette.Editor, palette.Surface, palette.Window, palette.Hover, palette.Pressed, palette.Colors["SelectionBrush"] })
        {
            Assert.True(palette.Text.ContrastWith(behind) >= 4.5, $"{palette.Text} on {behind}");
        }

        Assert.True(palette.OnAccent.ContrastWith(palette.AccentFill) >= 4.5);
    }

    [Fact]
    public void AnEmptyThemeIsTheDarkOne()
    {
        var palette = ThemeTranslator.Translate(ThemeOf());

        Assert.Equal(Palette.Dark.Editor, palette.Editor);
        Assert.Equal(Palette.Dark.Text, palette.Text);
    }

    [Fact]
    public void AThemeWithoutAnEditorTakesTheOneItBuildsOn()
    {
        var palette = ThemeTranslator.Translate(ThemeOf(
            new ThemeColor(NewerFrame, "EnvironmentBackground") { Background = 0xFFCCD5F0 },
            new ThemeColor(NewerWindow, "SolidBackgroundFillTertiary") { Background = 0xFFE4E8F1 },
            new ThemeColor(NewerWindow, "AccentFillDefault") { Background = 0xFF293452 }) with { Base = new Guid("de3dbbcd-f642-433c-8353-8f1df4370aba") });

        Assert.True(palette.IsLight);
        Assert.Equal(Palette.Light.Editor, palette.Editor);
        Assert.Equal(Rgb(0xE4E8F1), palette.Surface);
        Assert.Equal(Rgb(0xCCD5F0), palette.Window);
        Assert.Equal(Rgb(0x293452), palette.Colors["AccentBrush"]);
    }

    [Fact]
    public void AWindowThatIsTooDarkForTheTextTakesTheColorOfThePanes()
    {
        var palette = ThemeTranslator.Translate(ThemeOf(
            new ThemeColor(NewerFrame, "EnvironmentBackground") { Background = 0xFF3A456B },
            new ThemeColor(NewerWindow, "SolidBackgroundFillTertiary") { Background = 0xFFE4E8F1 }));

        Assert.True(palette.IsLight);
        Assert.Equal(Rgb(0xE4E8F1), palette.Window);
    }

    [Fact]
    public void AThemeThatWasChosenIsAppliedOnceItsExtensionRuns()
    {
        var messenger = new WeakReferenceMessenger();
        var service = new ThemeService(messenger);
        var list = new ExtensionThemesViewModel(service, messenger);

        service.Apply("Sample");
        Assert.Same(Palette.Dark, service.Palette);
        Assert.False(list.HasItems);

        var sample = Palette.Light.With("Sample", new Dictionary<string, Color>());
        service.Offer([sample]);

        Assert.Same(sample, service.Palette);
        Assert.True(list.IsLight);
        Assert.True(Assert.Single(list.Items).IsSelected);

        service.Apply("Dark");
        Assert.False(list.IsLight);
        Assert.False(list.Items[0].IsSelected);
    }

    [Fact]
    public async Task OnlyAThemeThatIsThereCanBeChosen()
    {
        await using var test = new ShellTestContext();

        test.Shell.SetThemeCommand.Execute("Sample");
        Assert.Equal("Dark", test.Shell.ThemeName);

        test.Theme.Offer([Palette.Light.With("Sample", new Dictionary<string, Color>())]);
        test.Shell.SetThemeCommand.Execute("Sample");
        Assert.Equal("Sample", test.Shell.ThemeName);
        Assert.False(test.Shell.IsDarkTheme);
        Assert.False(test.Shell.IsLightTheme);
    }

    private static ExtensionTheme ThemeOf(params IReadOnlyList<ThemeColor> colors) => new(Guid.NewGuid(), "Sample", Guid.Empty, colors);

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
