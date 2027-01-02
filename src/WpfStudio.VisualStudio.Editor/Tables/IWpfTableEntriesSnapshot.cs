using System.Windows;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Rows that draw some of their cells themselves.
    /// </summary>
    [Support(ApiSupport.Partial, "WpfStudio draws the rows itself, from their values.")]
    public interface IWpfTableEntriesSnapshot : ITableEntriesSnapshot
    {
        bool CanCreateDetailsContent(int index);

        bool TryCreateColumnContent(int index, string columnName, bool singleColumnView, out FrameworkElement content);

        bool TryCreateDetailsContent(int index, out FrameworkElement expandedContent);

        bool TryCreateDetailsStringContent(int index, out string content);

        bool TryCreateImageContent(int index, string columnName, bool singleColumnView, out ImageMoniker content);

        bool TryCreateStringContent(int index, string columnName, bool truncatedText, bool singleColumnView, out string content);

        bool TryCreateToolTip(int index, string columnName, out object toolTip);
    }
}
