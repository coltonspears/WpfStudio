namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A package of commands, windows and services.
/// </summary>
public interface IVsPackage
{
    int SetSite(OLE.Interop.IServiceProvider psp);

    int QueryClose(out int pfCanClose);

    int Close();

    int GetAutomationObject(string pszPropName, out object ppDisp);

    int CreateTool(ref Guid rguidPersistenceSlot);

    int ResetDefaults(uint grfFlags);

    int GetPropertyPage(ref Guid rguidPage, VSPROPSHEETPAGE[] ppage);
}
