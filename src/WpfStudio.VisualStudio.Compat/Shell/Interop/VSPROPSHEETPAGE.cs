namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A page of options as Windows describes it.
/// </summary>
public struct VSPROPSHEETPAGE
{
    public uint dwSize;
    public uint dwFlags;
    public IntPtr hwndDlg;
}
