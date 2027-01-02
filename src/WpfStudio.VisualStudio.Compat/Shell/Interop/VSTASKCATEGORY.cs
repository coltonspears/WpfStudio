namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What kind of entry of the Error List it is.
/// </summary>
public enum VSTASKCATEGORY
{
    CAT_ALL = 1,
    CAT_BUILDCOMPILE = 10,
    CAT_COMMENTS = 20,
    CAT_CODESENSE = 30,
    CAT_SHORTCUTS = 40,
    CAT_USER = 50,
    CAT_MISC = 60,
    CAT_HTML = 70
}
