using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Says whether extensions may change files. WpfStudio checks nothing out of source control, so only files that are read-only on disk are refused.
/// </summary>
internal sealed class EditPermissionService
{
    /// <summary>
    /// Creates the service.
    /// </summary>
    public EditPermissionService()
    {
        Interface = PartialObject.Of<IVsQueryEditQuerySave2>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IVsQueryEditQuerySave2 Interface { get; }

    public int QueryEditFiles(uint rgfQueryEdit, int cFiles, string[]? rgpszMkDocuments, uint[]? rgrgf, VSQEQS_FILE_ATTRIBUTE_DATA[]? rgFileInfo, out uint pfEditVerdict, out uint prgfMoreInfo)
    {
        var isLocked = (rgpszMkDocuments ?? []).Any(file => File.Exists(file) && File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        pfEditVerdict = (uint)(isLocked ? tagVSQueryEditResult.QER_EditNotOK : tagVSQueryEditResult.QER_EditOK);
        prgfMoreInfo = 0;

        return VSConstants.S_OK;
    }

    public int QuerySaveFile(string pszMkDocument, uint rgf, VSQEQS_FILE_ATTRIBUTE_DATA[]? pFileInfo, out uint pdwQSResult)
    {
        pdwQSResult = (uint)tagVSQuerySaveResult.QSR_SaveOK;

        return VSConstants.S_OK;
    }

    public int BeginQuerySaveBatch() => VSConstants.S_OK;

    public int EndQuerySaveBatch() => VSConstants.S_OK;
}
