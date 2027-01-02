namespace EnvDTE;

/// <summary>
/// The tree of the Solution Explorer.
/// </summary>
public interface UIHierarchy
{
    DTE DTE { get; }

    Window Parent { get; }

    UIHierarchyItems UIHierarchyItems { get; }

    object SelectedItems { get; }

    void DoDefaultAction();

    UIHierarchyItem GetItem(string Names);
}
