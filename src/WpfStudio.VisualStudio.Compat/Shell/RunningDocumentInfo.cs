using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// What the running document table knew about a document when it was asked.
/// </summary>
public struct RunningDocumentInfo
{
    private readonly IVsRunningDocumentTable4 _table;

    public RunningDocumentInfo(IVsRunningDocumentTable rdt, uint docCookie)
    {
        _table = rdt as IVsRunningDocumentTable4;
        DocCookie = docCookie;
        Sync();
    }

    public RunningDocumentInfo(IVsRunningDocumentTable rdt, string moniker)
        : this(rdt, (rdt as IVsRunningDocumentTable4)?.GetDocumentCookie(moniker) ?? VSConstants.VSCOOKIE_NIL)
    {
    }

    public uint DocCookie { get; set; }

    public uint Flags { get; set; }

    public uint ReadLocks { get; set; }

    public uint EditLocks { get; set; }

    public string Moniker { get; set; }

    public IVsHierarchy Hierarchy { get; set; }

    public uint ItemId { get; set; }

    public object DocData { get; set; }

    public Guid ProjectGuid { get; set; }

    public bool IsDocumentInitialized => IsValid;

    public bool IsHierarchyInitialized => IsValid;

    public bool IsValid => _table is not null && _table.IsCookieValid(DocCookie);

    public void Sync()
    {
        if (!IsValid)
        {
            return;
        }

        Flags = _table.GetDocumentFlags(DocCookie);
        ReadLocks = _table.GetDocumentReadLockCount(DocCookie);
        EditLocks = _table.GetDocumentEditLockCount(DocCookie);
        Moniker = _table.GetDocumentMoniker(DocCookie);
        DocData = _table.GetDocumentData(DocCookie);
        ProjectGuid = _table.GetDocumentProjectGuid(DocCookie);
        _table.GetDocumentHierarchyItem(DocCookie, out var hierarchy, out var item);
        Hierarchy = hierarchy;
        ItemId = item;
    }
}
