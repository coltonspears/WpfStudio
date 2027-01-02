using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Tells what an item of the solution is.
/// </summary>
public static class HierarchyUtilities
{
    private static readonly Guid PhysicalFile = new(EnvDTE.Constants.vsProjectItemKindPhysicalFile);
    private static readonly Guid PhysicalFolder = new(EnvDTE.Constants.vsProjectItemKindPhysicalFolder);
    private static readonly Guid SolutionFolder = new(EnvDTE80.ProjectKinds.vsProjectKindSolutionFolder);
    private static readonly Guid MiscellaneousFiles = new(EnvDTE.Constants.vsProjectKindMisc);

    public static bool IsSolutionOpen => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionExists_guid).IsActive;

    public static bool IsSolutionNode(IVsHierarchyItemIdentity identity)
    {
        return identity.IsRoot && identity.Hierarchy is IVsSolution;
    }

    public static bool IsProject(IVsHierarchyItemIdentity identity)
    {
        return identity.IsRoot && !IsSolutionNode(identity) && !IsSolutionFolder(identity) && !IsMiscellaneousProject(identity);
    }

    public static bool IsSolutionFolder(IVsHierarchyItemIdentity identity)
    {
        return identity.IsRoot && GetItemType(identity) == SolutionFolder;
    }

    public static bool IsMiscellaneousProject(IVsHierarchyItemIdentity identity)
    {
        return identity.IsRoot && GetItemType(identity) == MiscellaneousFiles;
    }

    public static bool IsPhysicalFile(IVsHierarchyItemIdentity identity)
    {
        return GetItemType(identity) == PhysicalFile;
    }

    public static bool IsPhysicalFolder(IVsHierarchyItemIdentity identity)
    {
        return GetItemType(identity) == PhysicalFolder;
    }

    // WpfStudio opens every project that it shows, and shows no project that isn't a file.
    public static bool IsStubHierarchy(IVsHierarchyItemIdentity identity)
    {
        return false;
    }

    public static bool IsVirtualProject(IVsHierarchyItemIdentity identity)
    {
        return false;
    }

    public static Guid GetItemType(IVsHierarchyItemIdentity identity)
    {
        var result = identity.NestedHierarchy.GetGuidProperty(identity.NestedItemID, (int)__VSHPROPID.VSHPROPID_TypeGuid, out var type);

        return ErrorHandler.Succeeded(result) ? type : Guid.Empty;
    }

    public static EnvDTE.Project GetProject(IVsHierarchyItem item)
    {
        return GetHierarchyProperty<EnvDTE.Project>(item.HierarchyIdentity.NestedHierarchy, VSConstants.VSITEMID_ROOT, (int)__VSHPROPID.VSHPROPID_ExtObject);
    }

    public static T GetHierarchyProperty<T>(IVsHierarchy hierarchy, uint itemId, int propertyId)
    {
        return TryGetHierarchyProperty<T>(hierarchy, itemId, propertyId, out var value) ? value : default;
    }

    public static bool TryGetHierarchyProperty<T>(IVsHierarchy hierarchy, uint itemId, int propertyId, out T value)
    {
        if (ErrorHandler.Succeeded(hierarchy.GetProperty(itemId, propertyId, out var found)) && found is T fitting)
        {
            value = fitting;

            return true;
        }

        value = default;

        return false;
    }
}
