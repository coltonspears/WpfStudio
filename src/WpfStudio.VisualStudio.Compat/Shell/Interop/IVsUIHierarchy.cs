using Microsoft.VisualStudio.OLE.Interop;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A tree of items that runs commands.
/// </summary>
public interface IVsUIHierarchy : IVsHierarchy
{
    new int SetSite(OLE.Interop.IServiceProvider psp);

    new int GetSite(out OLE.Interop.IServiceProvider ppSP);

    new int QueryClose(out int pfCanClose);

    new int Close();

    new int GetGuidProperty(uint itemid, int propid, out Guid pguid);

    new int SetGuidProperty(uint itemid, int propid, ref Guid rguid);

    new int GetProperty(uint itemid, int propid, out object pvar);

    new int SetProperty(uint itemid, int propid, object var);

    new int GetNestedHierarchy(uint itemid, ref Guid iidHierarchyNested, out IntPtr ppHierarchyNested, out uint pitemidNested);

    new int GetCanonicalName(uint itemid, out string pbstrName);

    new int ParseCanonicalName(string pszName, out uint pitemid);

    new int Unused0();

    new int AdviseHierarchyEvents(IVsHierarchyEvents pEventSink, out uint pdwCookie);

    new int UnadviseHierarchyEvents(uint dwCookie);

    new int Unused1();

    new int Unused2();

    new int Unused3();

    new int Unused4();

    int QueryStatusCommand(uint itemid, ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText);

    int ExecCommand(uint itemid, ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut);
}
