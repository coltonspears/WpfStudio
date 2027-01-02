using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// An extension's icon with round corners. Until it is there, and when there is none, the first letter of the
/// extension's name takes its place.
/// </summary>
public sealed class ExtensionIcon : FrameworkElement
{
    /// <summary>
    /// The icon.
    /// </summary>
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(
        nameof(Picture),
        typeof(ImageSource),
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// The extension's name.
    /// </summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// What is behind the letter.
    /// </summary>
    public static readonly DependencyProperty BackgroundProperty = Panel.BackgroundProperty.AddOwner(
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// The colour of the letter.
    /// </summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// What is behind the whole element. An icon that can't be seen on it gets a plate.
    /// </summary>
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface),
        typeof(Brush),
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// The plate behind an icon that can't be seen without one.
    /// </summary>
    public static readonly DependencyProperty PlateProperty = DependencyProperty.Register(
        nameof(Plate),
        typeof(Brush),
        typeof(ExtensionIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double CornerShare = 0.16;
    private const double PlateMarginShare = 0.1;
    private const double LetterShare = 0.46;

    /// <summary>
    /// Creates the element.
    /// </summary>
    public ExtensionIcon()
    {
        SetResourceReference(BackgroundProperty, "AccentSoftBrush");
        SetResourceReference(ForegroundProperty, "AccentBrush");
        SetResourceReference(SurfaceProperty, "EditorBrush");
        SetResourceReference(PlateProperty, "TextBrush");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    /// <summary>
    /// The icon.
    /// </summary>
    public ImageSource? Picture
    {
        get => (ImageSource?)GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    /// <summary>
    /// The extension's name.
    /// </summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// What is behind the whole element.
    /// </summary>
    public Brush? Surface
    {
        get => (Brush?)GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    /// <summary>
    /// The plate behind an icon that can't be seen without one.
    /// </summary>
    public Brush? Plate
    {
        get => (Brush?)GetValue(PlateProperty);
        set => SetValue(PlateProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        var area = new Rect(RenderSize);
        var radius = area.Width * CornerShare;
        if (Picture is { } picture)
        {
            DrawPicture(drawingContext, picture, area, radius);

            return;
        }

        drawingContext.DrawRoundedRectangle((Brush?)GetValue(BackgroundProperty), null, area, radius, radius);
        var letter = NewLetter(area.Height * LetterShare);
        drawingContext.DrawText(letter, new Point((area.Width - letter.Width) / 2, (area.Height - letter.Height) / 2));
    }

    private void DrawPicture(DrawingContext drawingContext, ImageSource picture, Rect area, double radius)
    {
        var place = area;
        if (Surface is SolidColorBrush surface && picture is BitmapSource bitmap && bitmap.IsLostOn(surface.Color))
        {
            drawingContext.DrawRoundedRectangle(Plate, null, area, radius, radius);
            place.Inflate(-area.Width * PlateMarginShare, -area.Height * PlateMarginShare);
        }

        drawingContext.PushClip(new RectangleGeometry(area, radius, radius));
        drawingContext.DrawImage(picture, FitInto(place, picture));
        drawingContext.Pop();
    }

    private static Rect FitInto(Rect area, ImageSource picture)
    {
        var scale = Math.Min(area.Width / picture.Width, area.Height / picture.Height);
        var size = new Size(picture.Width * scale, picture.Height * scale);

        return new Rect(new Point((area.Width - size.Width) / 2, (area.Height - size.Height) / 2), size);
    }

    private FormattedText NewLetter(double size)
    {
        var first = Title.FirstOrDefault(char.IsLetterOrDigit, '?');
        var face = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        return new FormattedText(
            char.ToUpperInvariant(first).ToString(),
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            face,
            size,
            (Brush)GetValue(ForegroundProperty),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
