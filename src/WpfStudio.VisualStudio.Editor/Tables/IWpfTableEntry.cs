using System.Windows;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// A row that draws some of its cells itself.
    /// </summary>
    [Support(ApiSupport.Partial, "WpfStudio draws the rows itself, from their values.")]
    public interface IWpfTableEntry : ITableEntry
    {
        bool CanCreateDetailsContent();

        bool TryCreateColumnContent(string columnName, bool singleColumnView, out FrameworkElement content);

        bool TryCreateDetailsContent(out FrameworkElement expandedContent);

        bool TryCreateDetailsStringContent(out string content);

        bool TryCreateImageContent(string columnName, bool singleColumnView, out ImageMoniker content);

        bool TryCreateStringContent(string columnName, bool truncatedText, bool singleColumnView, out string content);

        bool TryCreateToolTip(string columnName, out object toolTip);
    }
}
