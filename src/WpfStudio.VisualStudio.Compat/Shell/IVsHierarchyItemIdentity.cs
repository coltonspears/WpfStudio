using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Which project and which item of it an <see cref="IVsHierarchyItem"/> stands for.
/// </summary>
public interface IVsHierarchyItemIdentity
{
    IVsHierarchy Hierarchy { get; }

    uint ItemID { get; }

    IVsHierarchy NestedHierarchy { get; }

    uint NestedItemID { get; }

    bool IsNestedItem { get; }

    bool IsRoot { get; }
}
