namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// A place on the screen.
/// </summary>
/// <param name="X">The pixels from the left.</param>
/// <param name="Y">The pixels from the top.</param>
public readonly record struct ScreenPoint(double X, double Y);
