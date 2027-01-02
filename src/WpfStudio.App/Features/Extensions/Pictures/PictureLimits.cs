namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// Which pictures are of use, and how large they are kept.
/// </summary>
/// <param name="MaxWidth">A wider one is made smaller, in pixels.</param>
/// <param name="MinWidth">A narrower one is left out, in pixels.</param>
public sealed record PictureLimits(int MaxWidth, int MinWidth = 0);
