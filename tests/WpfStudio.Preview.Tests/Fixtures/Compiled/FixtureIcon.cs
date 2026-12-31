using System.Windows;
using System.Windows.Media;

namespace WpfStudio.PreviewFixture;

/// <summary>Attached properties of the project's own: one that takes a picture's address, and one that takes a text.</summary>
public static class FixtureIcon
{
    public static readonly DependencyProperty PictureProperty = DependencyProperty.RegisterAttached("Picture", typeof(ImageSource), typeof(FixtureIcon));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.RegisterAttached("Caption", typeof(string), typeof(FixtureIcon));

    public static ImageSource? GetPicture(DependencyObject element) => (ImageSource?)element.GetValue(PictureProperty);
    public static void SetPicture(DependencyObject element, ImageSource? value) => element.SetValue(PictureProperty, value);
    public static string? GetCaption(DependencyObject element) => (string?)element.GetValue(CaptionProperty);
    public static void SetCaption(DependencyObject element, string? value) => element.SetValue(CaptionProperty, value);
}
