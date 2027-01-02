using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the window: theme colours.
/// </summary>
public interface IVsUIShell5
{
    uint GetThemedColor(ref Guid colorCategory, [MarshalAs(UnmanagedType.LPWStr)] string colorName, uint colorType);

    bool ThemeWindow(IntPtr hwnd);
}
