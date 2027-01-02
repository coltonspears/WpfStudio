using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Goes from the rows of Solution Explorer to the objects by which extensions know them, and back.
/// </summary>
internal interface IRowItems
{
    /// <summary>
    /// The object for a row. Null when the solution has no such item.
    /// </summary>
    /// <param name="row">The row.</param>
    IVsHierarchyItem? ItemOf(ExplorerItem row);

    /// <summary>
    /// The row for an object. Null when the tree has none.
    /// </summary>
    /// <param name="item">The object.</param>
    ExplorerItem? RowOf(IVsHierarchyItem item);
}
