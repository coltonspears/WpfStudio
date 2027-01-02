using System.Windows;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell.TableManager;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// A row that leaves drawing to the table, unless the class that derives from it does it.
    /// </summary>
    public abstract class WpfTableEntryBase : TableEntryBase, IWpfTableEntry
    {
        public virtual bool CanCreateDetailsContent() => false;

        public virtual bool TryCreateColumnContent(string columnName, bool singleColumnView, out FrameworkElement content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateDetailsContent(out FrameworkElement expandedContent)
        {
            expandedContent = null;

            return false;
        }

        public virtual bool TryCreateDetailsStringContent(out string content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateImageContent(string columnName, bool singleColumnView, out ImageMoniker content)
        {
            content = default;

            return false;
        }

        public virtual bool TryCreateStringContent(string columnName, bool truncatedText, bool singleColumnView, out string content)
        {
            content = null;

            return false;
        }

        public virtual bool TryCreateToolTip(string columnName, out object toolTip)
        {
            toolTip = null;

            return false;
        }
    }
}
