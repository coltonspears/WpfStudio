using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Tells extensions what happens to the tabs of files and to extensions' windows.
/// </summary>
internal interface IFrameNews
{
    /// <summary>
    /// Those who want to hear of it.
    /// </summary>
    Registrations<IVsWindowFrameEvents> Listeners { get; }
}
