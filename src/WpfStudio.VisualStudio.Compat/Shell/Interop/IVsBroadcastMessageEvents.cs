namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about messages to every window.
/// </summary>
public interface IVsBroadcastMessageEvents
{
    int OnBroadcastMessage(uint msg, IntPtr wParam, IntPtr lParam);
}
