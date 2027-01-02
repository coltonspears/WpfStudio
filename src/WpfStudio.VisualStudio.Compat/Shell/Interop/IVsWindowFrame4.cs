namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of a window frame: where it is on the screen.
/// </summary>
public interface IVsWindowFrame4
{
    bool GetWindowScreenRect(out int screenLeft, out int screenTop, out int screenWidth, out int screenHeight);
}
