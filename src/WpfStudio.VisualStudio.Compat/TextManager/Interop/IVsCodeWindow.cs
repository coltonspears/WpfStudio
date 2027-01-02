using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// A tab with one or two editors on the same text.
/// </summary>
[ComImport]
[Guid("8560CECD-DFAC-4F7B-9D2A-E6D9810F3443")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsCodeWindow
{
    [PreserveSig]
    int Close();

    [PreserveSig]
    int GetBuffer(out IVsTextLines ppBuffer);

    [PreserveSig]
    int GetEditorCaption(READONLYSTATUS dwReadOnly, out string pbstrEditorCaption);

    [PreserveSig]
    int GetLastActiveView(out IVsTextView ppView);

    [PreserveSig]
    int GetPrimaryView(out IVsTextView ppView);

    [PreserveSig]
    int GetSecondaryView(out IVsTextView ppView);

    [PreserveSig]
    int GetViewClassID(out Guid pclsidView);

    [PreserveSig]
    int SetBaseEditorCaption(string[] pszBaseEditorCaption);

    [PreserveSig]
    int SetBuffer(IVsTextLines pBuffer);

    [PreserveSig]
    int SetViewClassID(ref Guid clsidView);
}
