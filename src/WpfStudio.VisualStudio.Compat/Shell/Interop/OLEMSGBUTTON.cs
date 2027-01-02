namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The buttons of a message box.
/// </summary>
public enum OLEMSGBUTTON
{
    OLEMSGBUTTON_OK = 0,
    OLEMSGBUTTON_OKCANCEL = 1,
    OLEMSGBUTTON_ABORTRETRYIGNORE = 2,
    OLEMSGBUTTON_YESNOCANCEL = 3,
    OLEMSGBUTTON_YESNO = 4,
    OLEMSGBUTTON_RETRYCANCEL = 5,
    OLEMSGBUTTON_YESALLNOCANCEL = 6
}
