using System.Collections;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A simpler way to the open documents.
/// </summary>
public class RunningDocumentTable : IEnumerable<RunningDocumentInfo>
{
    private readonly IVsRunningDocumentTable _table;

    public RunningDocumentTable()
        : this(ServiceProvider.GlobalProvider)
    {
    }

    public RunningDocumentTable(IServiceProvider site)
        : this((IVsRunningDocumentTable)site.GetService(typeof(SVsRunningDocumentTable)))
    {
    }

    public RunningDocumentTable(IVsRunningDocumentTable rdt)
    {
        _table = rdt ?? throw new ArgumentNullException(nameof(rdt));
    }

    public uint Advise(IVsRunningDocTableEvents sink)
    {
        ErrorHandler.ThrowOnFailure(_table.AdviseRunningDocTableEvents(sink, out var cookie));

        return cookie;
    }

    public void Unadvise(uint cookie)
    {
        ErrorHandler.ThrowOnFailure(_table.UnadviseRunningDocTableEvents(cookie));
    }

    public RunningDocumentInfo GetDocumentInfo(uint docCookie)
    {
        return new RunningDocumentInfo(_table, docCookie);
    }

    public RunningDocumentInfo GetDocumentInfo(string moniker)
    {
        return new RunningDocumentInfo(_table, moniker);
    }

    public object FindDocument(string moniker)
    {
        return GetDocumentInfo(moniker).DocData;
    }

    public object FindDocument(string moniker, out uint docCookie)
    {
        return FindDocument(moniker, out _, out _, out docCookie);
    }

    public object FindDocument(string moniker, out IVsHierarchy hierarchy, out uint itemid, out uint docCookie)
    {
        var document = GetDocumentInfo(moniker);
        hierarchy = document.Hierarchy;
        itemid = document.IsValid ? document.ItemId : VSConstants.VSITEMID_NIL;
        docCookie = document.DocCookie;

        return document.DocData;
    }

    public IVsHierarchy GetHierarchyItem(string moniker)
    {
        return GetDocumentInfo(moniker).Hierarchy;
    }

    public string GetRunningDocumentContents(string path)
    {
        return TextOf(GetDocumentInfo(path));
    }

    public string GetRunningDocumentContents(uint docCookie)
    {
        return TextOf(GetDocumentInfo(docCookie));
    }

    public string SaveFileIfDirty(string fullPath)
    {
        var document = GetDocumentInfo(fullPath);
        if (document.IsValid)
        {
            ErrorHandler.ThrowOnFailure(_table.SaveDocuments(0, null, VSConstants.VSITEMID_NIL, document.DocCookie));
        }

        return fullPath;
    }

    public void LockDocument(_VSRDTFLAGS lockType, uint cookie)
    {
        ErrorHandler.ThrowOnFailure(_table.LockDocument((uint)lockType, cookie));
    }

    public IEnumerator<RunningDocumentInfo> GetEnumerator()
    {
        ErrorHandler.ThrowOnFailure(_table.GetRunningDocumentsEnum(out var documents));
        var next = new uint[1];
        while (documents.Next(1, next, out var count) == VSConstants.S_OK && count == 1)
        {
            yield return GetDocumentInfo(next[0]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private static string TextOf(RunningDocumentInfo document)
    {
        if (document.DocData is not IVsTextLines lines)
        {
            return null;
        }

        ErrorHandler.ThrowOnFailure(lines.GetLastLineIndex(out var line, out var column));
        ErrorHandler.ThrowOnFailure(lines.GetLineText(0, 0, line, column, out var text));

        return text;
    }
}
