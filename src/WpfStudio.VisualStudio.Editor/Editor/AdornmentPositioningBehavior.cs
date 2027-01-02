namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// What a drawing moves with.
/// </summary>
public enum AdornmentPositioningBehavior
{
    /// <summary>
    /// Its owner moves it.
    /// </summary>
    OwnerControlled = 0,

    /// <summary>
    /// It stays where it is on the screen.
    /// </summary>
    ViewportRelative = 1,

    /// <summary>
    /// It moves with its text.
    /// </summary>
    TextRelative = 2,
}
