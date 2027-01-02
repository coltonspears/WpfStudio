namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// Where an element is, in units of 1/96 inch from the top left corner.
/// </summary>
/// <param name="Left">From the left.</param>
/// <param name="Top">From the top.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
public sealed record ElementBounds(double Left, double Top, double Width, double Height);
