namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A project, folder or file of the solution, with its parent and children.
/// </summary>
public interface IVsHierarchyItem : ISupportDisposalNotification, System.ComponentModel.INotifyPropertyChanging
{
    string CanonicalName { get; }

    string Text { get; }

    IVsHierarchyItem Parent { get; }

    IEnumerable<IVsHierarchyItem> Children { get; }

    bool AreChildrenRealized { get; }

    IVsHierarchyItemIdentity HierarchyIdentity { get; }

    bool IsBold { get; set; }

    bool IsCut { get; set; }
}
