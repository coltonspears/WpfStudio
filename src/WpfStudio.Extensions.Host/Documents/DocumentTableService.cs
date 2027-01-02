using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The running document table as extensions see it. Its members are those of <see cref="IDocumentTableObject"/> that work.
/// </summary>
internal sealed class DocumentTableService
{
    private readonly IRunningDocuments _running;
    private readonly IIdeDocuments _documents;
    private readonly IOpenProjects _projects;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="running">The open files.</param>
    /// <param name="documents">Saves them.</param>
    /// <param name="projects">The projects they belong to.</param>
    public DocumentTableService(IRunningDocuments running, IIdeDocuments documents, IOpenProjects projects)
    {
        _running = running;
        _documents = documents;
        _projects = projects;
        Interface = PartialObject.Of<IDocumentTableObject>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IDocumentTableObject Interface { get; }

    public int AdviseRunningDocTableEvents(IVsRunningDocTableEvents pSink, out uint pdwCookie) => _running.Add(pSink, out pdwCookie);

    public int UnadviseRunningDocTableEvents(uint dwCookie) => _running.Remove(dwCookie);

    public int GetRunningDocumentsEnum(out IEnumRunningDocuments ppenum)
    {
        ppenum = new DocumentEnumerator([.. _running.All.Select(document => document.Cookie)]);

        return VSConstants.S_OK;
    }

    public int FindAndLockDocument(uint dwRDTLockType, string pszMkDocument, out IVsHierarchy? ppHier, out uint pitemid, out nint ppunkDocData, out uint pdwCookie)
    {
        var document = _running.Find(pszMkDocument);
        pdwCookie = document?.Cookie ?? VSConstants.VSCOOKIE_NIL;
        ppunkDocData = document is null ? 0 : Marshal.GetIUnknownForObject(document.Data);
        (ppHier, pitemid) = _projects.PlaceOf(pszMkDocument);
        if (document is not null)
        {
            LockDocument(dwRDTLockType, document.Cookie);
        }

        return document is null ? VSConstants.S_FALSE : VSConstants.S_OK;
    }

    public int GetDocumentInfo(uint docCookie, out uint pgrfRDTFlags, out uint pdwReadLocks, out uint pdwEditLocks, out string? pbstrMkDocument, out IVsHierarchy? ppHier, out uint pitemid, out nint ppunkDocData)
    {
        var document = _running.Find(docCookie);
        (pgrfRDTFlags, pdwReadLocks, pdwEditLocks) = (0, document?.ReadLocks ?? 0, document?.EditLocks ?? 0);
        pbstrMkDocument = document?.Document.Path;
        (ppHier, pitemid) = _projects.PlaceOf(document?.Document.Path);
        ppunkDocData = document is null ? 0 : Marshal.GetIUnknownForObject(document.Data);

        return document is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    public int LockDocument(uint grfRDTLockType, uint dwCookie) => Count(grfRDTLockType, dwCookie, 1);

    public int UnlockDocument(uint grfRDTLockType, uint dwCookie) => Count(grfRDTLockType, dwCookie, -1);

    public int SaveDocuments(uint grfSaveOpts, IVsHierarchy? pHier, uint itemid, uint docCookie)
    {
        var project = _projects.Find(pHier);
        var chosen = docCookie != VSConstants.VSCOOKIE_NIL
            ? _running.All.Where(document => document.Cookie == docCookie)
            : _running.All.Where(document => project is null || project.Tree.Find(document.Document.Path) is not null);
        var isSaved = true;
        foreach (var document in chosen.Where(document => document.Document.IsDirty).ToList())
        {
            isSaved &= UiWait.For(() => _documents.SaveAsync(document.Document));
        }

        return isSaved ? VSConstants.S_OK : VSConstants.OLE_E_PROMPTSAVECANCELLED;
    }

    public bool IsCookieValid(uint cookie) => _running.Find(cookie) is not null;

    public bool IsMonikerValid(string moniker) => _running.Find(moniker) is not null;

    public string GetDocumentMoniker(uint cookie) => Get(cookie).Document.Path;

    public uint GetDocumentCookie(string moniker) => _running.Find(moniker)?.Cookie ?? VSConstants.VSCOOKIE_NIL;

    public uint GetDocumentFlags(uint cookie) => 0;

    public object GetDocumentData(uint cookie) => Get(cookie).Data;

    public void GetDocumentHierarchyItem(uint cookie, out IVsHierarchy? hierarchy, out uint itemID) => (hierarchy, itemID) = _projects.PlaceOf(Get(cookie).Document.Path);

    public Guid GetDocumentProjectGuid(uint cookie) => _projects.OwnerOf(Get(cookie).Document.Path)?.Id ?? Guid.Empty;

    public uint GetDocumentReadLockCount(uint cookie) => Get(cookie).ReadLocks;

    public uint GetDocumentEditLockCount(uint cookie) => Get(cookie).EditLocks;

    private RunningDocument Get(uint cookie) => _running.Find(cookie) ?? throw new ArgumentException($"No open file has the number {cookie}.", nameof(cookie));

    private int Count(uint kind, uint cookie, int change)
    {
        if (_running.Find(cookie) is not { } document)
        {
            return VSConstants.E_INVALIDARG;
        }

        var locks = (_VSRDTFLAGS)kind;
        document.ReadLocks = locks.HasFlag(_VSRDTFLAGS.RDT_ReadLock) ? (uint)Math.Max(0, document.ReadLocks + change) : document.ReadLocks;
        document.EditLocks = locks.HasFlag(_VSRDTFLAGS.RDT_EditLock) ? (uint)Math.Max(0, document.EditLocks + change) : document.EditLocks;

        return VSConstants.S_OK;
    }
}
