namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What to do with an item in the tree.
/// </summary>
public enum EXPANDFLAGS
{
    EXPF_ExpandFolder = 0,
    EXPF_CollapseFolder = 1,
    EXPF_ExpandFolderRecursively = 2,
    EXPF_ExpandParentsToShowItem = 3,
    EXPF_SelectItem = 4,
    EXPF_BoldItem = 5,
    EXPF_ExtendSelectItem = 6,
    EXPF_AddSelectItem = 7,
    EXPF_UnSelectItem = 8
}
