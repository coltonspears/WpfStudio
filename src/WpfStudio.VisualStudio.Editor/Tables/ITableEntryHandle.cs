using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// A row as the table shows it.
    /// </summary>
    public interface ITableEntryHandle : ITableEntry
    {
        bool AreDetailsShown { get; set; }

        bool CanShowDetails { get; }

        bool HasVerticalContent { get; }

        [Support(ApiSupport.Partial, "The selection of the Problems pane isn't passed on.")]
        bool IsSelected { get; set; }

        bool IsVisible { get; }

        void EnsureVisible();

        bool NavigateTo(bool isPreview);

        bool NavigateToHelp();

        ITableEntriesSnapshot PinSnapshot();

        void UnpinSnapshot();

        bool TryGetEntry(out ITableEntry tableEntry);

        [Support(ApiSupport.Partial, "Says that there is none.")]
        bool TryGetFactory(out ITableEntriesSnapshotFactory factory, out int versionNumber, out int index);

        [Support(ApiSupport.Partial, "Says that there is none.")]
        bool TryGetSnapshot(out ITableEntriesSnapshot snapshot, out int index);
    }
}
