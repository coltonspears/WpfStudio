using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Imaging;

namespace Microsoft.VisualStudio.Extensibility.UI.Xaml;

/// <summary>
/// Shows a picture by its name, such as KnownMonikers.AddClass.
/// </summary>
public class Image : Decorator
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(object), typeof(Image), new PropertyMetadata(null, OnSourceChanged));

    private const double UsualSize = 16;

    public Image()
    {
        Width = UsualSize;
        Height = UsualSize;
        Child = new System.Windows.Controls.Image();
    }

    public object Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var name = e.NewValue?.ToString() ?? "";
        ((System.Windows.Controls.Image)((Image)d).Child).Source = OwnImages.ImageOf(KnownImages.GlyphOf(name[(name.LastIndexOf('.') + 1)..]));
    }
}
