namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the selection and the states of the IDE.
/// </summary>
public interface IVsSelectionEvents
{
    int OnSelectionChanged(IVsHierarchy pHierOld, uint itemidOld, IVsMultiItemSelect pMISOld, ISelectionContainer pSCOld, IVsHierarchy pHierNew, uint itemidNew, IVsMultiItemSelect pMISNew, ISelectionContainer pSCNew);

    int OnElementValueChanged(uint elementid, object varValueOld, object varValueNew);

    int OnCmdUIContextChanged(uint dwCmdUICookie, int fActive);
}
