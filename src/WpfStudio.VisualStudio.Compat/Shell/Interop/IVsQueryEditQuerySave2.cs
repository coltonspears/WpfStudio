namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Asks before files are changed or saved.
/// </summary>
public interface IVsQueryEditQuerySave2
{
    int QueryEditFiles(uint rgfQueryEdit, int cFiles, string[] rgpszMkDocuments, uint[] rgrgf, VSQEQS_FILE_ATTRIBUTE_DATA[] rgFileInfo, out uint pfEditVerdict, out uint prgfMoreInfo);

    int QuerySaveFile(string pszMkDocument, uint rgf, VSQEQS_FILE_ATTRIBUTE_DATA[] pFileInfo, out uint pdwQSResult);

    int BeginQuerySaveBatch();

    int EndQuerySaveBatch();
}
