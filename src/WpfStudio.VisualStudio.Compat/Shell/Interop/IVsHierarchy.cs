namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A tree of items, such as a project and its files.
/// </summary>
public interface IVsHierarchy
{
    int SetSite(OLE.Interop.IServiceProvider psp);

    int GetSite(out OLE.Interop.IServiceProvider ppSP);

    int QueryClose(out int pfCanClose);

    int Close();

    int GetGuidProperty(uint itemid, int propid, out Guid pguid);

    int SetGuidProperty(uint itemid, int propid, ref Guid rguid);

    int GetProperty(uint itemid, int propid, out object pvar);

    int SetProperty(uint itemid, int propid, object var);

    int GetNestedHierarchy(uint itemid, ref Guid iidHierarchyNested, out IntPtr ppHierarchyNested, out uint pitemidNested);

    int GetCanonicalName(uint itemid, out string pbstrName);

    int ParseCanonicalName(string pszName, out uint pitemid);

    int Unused0();

    int AdviseHierarchyEvents(IVsHierarchyEvents pEventSink, out uint pdwCookie);

    int UnadviseHierarchyEvents(uint dwCookie);

    int Unused1();

    int Unused2();

    int Unused3();

    int Unused4();
}
