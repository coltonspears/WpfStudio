namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Says whether a state began or ended.
/// </summary>
public class UIContextChangedEventArgs : EventArgs
{
    public UIContextChangedEventArgs(bool activated)
    {
        Activated = activated;
    }

    public bool Activated { get; }

    internal static UIContextChangedEventArgs From(bool activated)
    {
        return new UIContextChangedEventArgs(activated);
    }
}
