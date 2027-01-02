using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Services;

/// <summary>The current theme: recolours the application's brushes, its window frames and the syntax colours, then announces <see cref="ThemeChangedMessage"/> so views can refresh non-brush theme state.</summary>
public interface IThemeService
{
    Palette Palette { get; }

    /// <summary>
    /// The themes of extensions, beside the built-in ones.
    /// </summary>
    IReadOnlyList<Palette> Offered { get; }

    /// <summary>
    /// Says which themes extensions have. One that was asked for before it was known is applied now. A <see cref="ThemesOfferedMessage"/> follows.
    /// </summary>
    /// <param name="themes">All of them.</param>
    void Offer(IReadOnlyList<Palette> themes);

    void Apply(string name);
    /// <summary>Colours a window's frame with the current palette once it has a handle.</summary>
    void Track(Window window);
}

/// <summary>Application palette and dynamic syntax brushes shared by source and SQL editors.</summary>
public sealed class ThemeService(IMessenger messenger) : IThemeService
{
    private bool _syntaxConfigured;
    private string _wanted = Palette.Dark.Name;
    /// <summary>What the last <see cref="Apply"/> put into the application's resources.</summary>
    private ResourceDictionary? _colors;

    public Palette Palette { get; private set; } = Palette.Dark;

    /// <inheritdoc/>
    public IReadOnlyList<Palette> Offered { get; private set; } = [];

    /// <inheritdoc/>
    public void Offer(IReadOnlyList<Palette> themes)
    {
        Offered = themes;
        if (Find(_wanted) != Palette)
        {
            Apply(_wanted);
        }

        messenger.Send(new ThemesOfferedMessage());
    }

    public void Track(Window window)
    {
        if (new System.Windows.Interop.WindowInteropHelper(window).Handle != IntPtr.Zero) WindowChromeService.ApplyFrame(window, Palette);
        else window.SourceInitialized += (_, _) => WindowChromeService.ApplyFrame(window, Palette);
    }

    public void Apply(string name)
    {
        _wanted = name;
        Palette = Find(name);
        // The Application belongs to the thread that created it, WpfStudio's UI thread, and its resources and windows can only be
        // reached there. From any other thread (in tests, where another class created the process's one Application) the palette
        // is posted to that thread rather than waited for, which could deadlock (A9).
        if (Application.Current is { } app)
        {
            if (app.Dispatcher.CheckAccess()) ApplyResources(app);
            else _ = app.Dispatcher.BeginInvoke(() => ApplyResources(app));
        }
        messenger.Send(new ThemeChangedMessage(Palette));
    }

    private Palette Find(string name) =>
        Offered.FirstOrDefault(theme => theme.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Palette.For(name);

    private void ApplyResources(Application app)
    {
        // One dictionary put in the place of the last one: WPF then goes through the elements of every window once, not once for each colour.
        var colors = new ResourceDictionary { [Palette.ResourceKey] = Palette };
        foreach (var (key, color) in Palette.Colors)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            colors[key] = brush;
        }
        colors[SystemColors.ControlBrushKey] = colors["SurfaceBrush"];
        colors[SystemColors.ControlTextBrushKey] = colors["TextBrush"];
        colors[SystemColors.WindowBrushKey] = colors["EditorBrush"];
        colors[SystemColors.WindowTextBrushKey] = colors["TextBrush"];
        colors[SystemColors.MenuBrushKey] = colors["SurfaceBrush"];
        colors[SystemColors.MenuTextBrushKey] = colors["TextBrush"];
        colors[SystemColors.HighlightBrushKey] = colors["SelectionBrush"];
        colors[SystemColors.HighlightTextBrushKey] = colors["TextBrush"];
        colors[SystemColors.InactiveSelectionHighlightBrushKey] = colors["InactiveSelectionBrush"];
        colors[SystemColors.InactiveSelectionHighlightTextBrushKey] = colors["TextBrush"];
        colors[SystemColors.GrayTextBrushKey] = colors["SubtleBrush"];
        var merged = app.Resources.MergedDictionaries;
        if (_colors is not null && merged.IndexOf(_colors) is >= 0 and var at) merged[at] = colors;
        else merged.Add(colors);
        _colors = colors;
        if (!_syntaxConfigured)
        {
            // Editors that name a definition themselves, such as a bound SyntaxHighlighting="C#", find these themed as well.
            foreach (var language in new[] { "C#", "XML", "JavaScript" }) SyntaxHighlightingSelector.Definition(language);
            _syntaxConfigured = true;
        }
        foreach (Window window in app.Windows) { window.InvalidateVisual(); WindowChromeService.ApplyFrame(window, Palette); }
    }
}
