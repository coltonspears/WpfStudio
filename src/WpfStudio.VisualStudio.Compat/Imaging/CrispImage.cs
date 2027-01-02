using Microsoft.VisualStudio.Imaging.Interop;

namespace Microsoft.VisualStudio.Imaging;

/// <summary>
/// Shows a picture of the image catalogue.
/// </summary>
public class CrispImage : System.Windows.Controls.Image
{
    public static readonly System.Windows.DependencyProperty MonikerProperty = System.Windows.DependencyProperty.Register(
        nameof(Moniker), typeof(ImageMoniker), typeof(CrispImage), new System.Windows.FrameworkPropertyMetadata(default(ImageMoniker), OnMonikerChanged));

    public static readonly System.Windows.DependencyProperty GrayscaleProperty = System.Windows.DependencyProperty.Register(
        nameof(Grayscale), typeof(bool), typeof(CrispImage), new System.Windows.PropertyMetadata(false));

    public ImageMoniker Moniker
    {
        get => (ImageMoniker)GetValue(MonikerProperty);
        set => SetValue(MonikerProperty, value);
    }

    public bool Grayscale
    {
        get => (bool)GetValue(GrayscaleProperty);
        set => SetValue(GrayscaleProperty, value);
    }

    private static void OnMonikerChanged(System.Windows.DependencyObject d, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        ((CrispImage)d).Source = OwnImages.ImageOf((ImageMoniker)e.NewValue);
    }
}
