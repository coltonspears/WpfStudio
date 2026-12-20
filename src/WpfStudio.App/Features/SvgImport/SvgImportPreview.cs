using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfStudio.Core.Wpf.SvgImport;

namespace WpfStudio.App.Features.SvgImport;

/// <summary>
/// Loads the importer's generated XAML with <see cref="XamlReader"/>, the way the user's own application will, and gives back
/// a factory of preview elements. A failure throws, with WPF's own message, so the preview shows it instead of a picture.
/// </summary>
public static class SvgImportPreviewLoader
{
    /// <summary>
    /// Larger results are not previewed: parsing them would hold up the UI thread. A Viewbox is parsed once per preview cell,
    /// so its limit is lower.
    /// </summary>
    public static int MaxPreviewLength(SvgImportOutput output) => output == SvgImportOutput.Viewbox ? 64 * 1024 : 256 * 1024;

    /// <summary>
    /// Parses <paramref name="xaml"/> written in <paramref name="output"/> form and returns a function that makes one preview
    /// element for a given foreground. Must run on a thread with a dispatcher (STA), as all WPF elements do.
    /// </summary>
    public static Func<Brush, FrameworkElement> Load(string xaml, SvgImportOutput output)
    {
        switch (output)
        {
            case SvgImportOutput.DrawingImage:
            {
                var image = Resource<DrawingImage>(xaml);
                if (!image.IsFrozen && image.CanFreeze) image.Freeze();
                return _ => new Image { Source = image, Stretch = Stretch.Uniform };
            }
            case SvgImportOutput.PathData:
            {
                var geometry = Resource<Geometry>(xaml);
                if (!geometry.IsFrozen && geometry.CanFreeze) geometry.Freeze();
                return foreground => new Path { Data = geometry, Fill = foreground, Stretch = Stretch.Uniform };
            }
            default:
            {
                // A visual has one parent, so each preview cell gets its own copy; the first parse proves the XAML loads.
                FrameworkElement? first = Viewbox(xaml);
                return _ =>
                {
                    var element = first ?? Viewbox(xaml);
                    first = null;
                    return element;
                };
            }
        }
    }

    /// <summary>The generated XAML inside a dictionary that declares the namespaces a XAML file declares at its root.</summary>
    public static string InDictionary(string xaml) =>
        $"<ResourceDictionary xmlns=\"{SvgImportConverter.PresentationNamespace}\" xmlns:x=\"{SvgImportConverter.XamlNamespace}\">{xaml}</ResourceDictionary>";

    private static T Resource<T>(string xaml) where T : class
    {
        var dictionary = (ResourceDictionary)XamlReader.Parse(InDictionary(xaml));
        return dictionary.Values.OfType<T>().SingleOrDefault() ?? throw new InvalidOperationException($"The XAML holds no {typeof(T).Name}.");
    }

    public static Viewbox Viewbox(string xaml)
    {
        var holder = (Border)XamlReader.Parse($"<Border xmlns=\"{SvgImportConverter.PresentationNamespace}\" xmlns:x=\"{SvgImportConverter.XamlNamespace}\">{xaml}</Border>");
        var viewbox = holder.Child as Viewbox ?? throw new InvalidOperationException("The XAML holds no Viewbox.");
        holder.Child = null;
        return viewbox;
    }
}

/// <summary>
/// The importer's preview: the generated XAML drawn at 16, 32 and 128 pixels on a light and then a dark background, each with a
/// foreground of its own, so a picture that takes its colour from Foreground shows both ways. Built in code: it has no
/// template parts and nothing to style.
/// </summary>
public sealed class SvgImportPreview : Border
{
    public static readonly DependencyProperty XamlProperty = DependencyProperty.Register(
        nameof(Xaml), typeof(string), typeof(SvgImportPreview), new PropertyMetadata(null, (target, _) => ((SvgImportPreview)target).Rebuild()));

    public static readonly DependencyProperty OutputProperty = DependencyProperty.Register(
        nameof(Output), typeof(SvgImportOutput), typeof(SvgImportPreview), new PropertyMetadata(SvgImportOutput.DrawingImage, (target, _) => ((SvgImportPreview)target).Rebuild()));

    private static readonly double[] Sizes = [16, 32, 128];

    public string? Xaml
    {
        get => (string?)GetValue(XamlProperty);
        set => SetValue(XamlProperty, value);
    }

    public SvgImportOutput Output
    {
        get => (SvgImportOutput)GetValue(OutputProperty);
        set => SetValue(OutputProperty, value);
    }

    /// <summary>The message shown in place of the pictures, or null while they show; for tests.</summary>
    public string? Problem { get; private set; }

    private void Rebuild()
    {
        Problem = null;
        var xaml = Xaml;
        if (string.IsNullOrEmpty(xaml))
        {
            Child = null;
            return;
        }
        if (xaml.Length > SvgImportPreviewLoader.MaxPreviewLength(Output))
        {
            Child = Message("This result is too large to preview here. Insert or copy it to see it in place.", danger: false);
            return;
        }
        try
        {
            var create = SvgImportPreviewLoader.Load(xaml, Output);
            // One row: the three sizes on light, then the three on dark.
            var grid = new Grid();
            for (int i = 0; i < 2 * Sizes.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var backgrounds = new[] { Frozen(Colors.White), Frozen(Color.FromRgb(0x1E, 0x1E, 0x1E)) };
            var foregrounds = new[] { Frozen(Color.FromRgb(0x1E, 0x1E, 0x1E)), Frozen(Colors.White) };
            for (int theme = 0; theme < 2; theme++)
                for (int index = 0; index < Sizes.Length; index++)
                {
                    var size = Sizes[index];
                    var cell = new Border
                    {
                        Background = backgrounds[theme], Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(theme == 1 && index == 0 ? 18 : 0, 0, 6, 0),
                        ToolTip = $"{size} px on {(theme == 0 ? "light" : "dark")}",
                        Child = new ContentControl
                        {
                            Width = size, Height = size, Foreground = foregrounds[theme], Focusable = false, IsTabStop = false, Content = create(foregrounds[theme]),
                        },
                    };
                    Grid.SetColumn(cell, theme * Sizes.Length + index);
                    grid.Children.Add(cell);
                }
            Child = grid;
        }
        catch (Exception ex)
        {
            // The generated XAML should always load; if it does not, WPF's message is what the user needs to report it.
            Child = Message("The generated XAML does not load in WPF: " + ex.Message, danger: true);
        }
    }

    private TextBlock Message(string text, bool danger)
    {
        Problem = text;
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, danger ? "DangerBrush" : "MutedBrush");
        return block;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
