namespace WpfStudio.App.Features.Extensions.Session;

/// <summary>
/// A part of the window that asks extensions for something once they run.
/// </summary>
public interface ISessionPart
{
    /// <summary>
    /// Extensions run from now on.
    /// </summary>
    void Begin();
}
