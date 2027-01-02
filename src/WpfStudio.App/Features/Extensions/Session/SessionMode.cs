namespace WpfStudio.App.Features.Extensions.Session;

/// <summary>
/// Which extensions may run.
/// </summary>
public enum SessionMode
{
    /// <summary>
    /// Every extension that is turned on.
    /// </summary>
    Normal,

    /// <summary>
    /// None, to find out whether an extension causes a problem or to turn one off that does.
    /// </summary>
    Safe
}
