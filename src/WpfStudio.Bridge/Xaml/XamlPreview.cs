namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// A XAML file as a picture.
/// </summary>
/// <param name="Picture">The picture as a PNG file. Empty when nothing could be drawn.</param>
/// <param name="Width">Its width in pixels. 0 when nothing could be drawn.</param>
/// <param name="Height">Its height in pixels. 0 when nothing could be drawn.</param>
/// <param name="Scenarios">The names of the sample scenes that the project declares for it.</param>
/// <param name="Problems">What went wrong while drawing.</param>
public sealed record XamlPreview(IReadOnlyList<byte> Picture, int Width, int Height, IReadOnlyList<string> Scenarios, IReadOnlyList<string> Problems);
