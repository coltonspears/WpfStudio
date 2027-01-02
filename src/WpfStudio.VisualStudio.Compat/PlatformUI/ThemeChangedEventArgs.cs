namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// Says that the theme changed.
/// </summary>
public class ThemeChangedEventArgs : EventArgs
{
    public ThemeChangedEventArgs(int message)
    {
        Message = message;
    }

    public int Message { get; }
}
