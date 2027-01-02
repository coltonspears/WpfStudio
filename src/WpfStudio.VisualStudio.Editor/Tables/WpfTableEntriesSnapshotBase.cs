using System.Windows;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell.TableManager;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Rows that leave drawing to the table, unless the class that derives from it does it.
    /// </summary>
    public abstract class WpfTableEntriesSnapshotBase : TableEntriesSnapshotBase, IWpfTableEntriesSnapshot
    {
        public virtual bool CanCreateDetailsContent(int index) => false;

        public virtual bool TryCreateColumnContent(int index, string columnName, bool singleColumnView, out FrameworkElement content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateDetailsContent(int index, out FrameworkElement expandedContent)
        {
            expandedContent = null;

            return false;
        }

        public virtual bool TryCreateDetailsStringContent(int index, out string content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateImageContent(int index, string columnName, bool singleColumnView, out ImageMoniker content)
        {
            content = default;

            return false;
        }

        public virtual bool TryCreateStringContent(int index, string columnName, bool truncatedText, bool singleColumnView, out string content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateToolTip(int index, string columnName, out object toolTip)
        {
            toolTip = null;

            return false;
        }
    }
}
