using System.Collections.Generic;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Takes the entries of a source.
    /// </summary>
    public interface ITableDataSink
    {
        bool IsStable { get; set; }

        void AddEntries(IReadOnlyList<ITableEntry> newEntries, bool removeAllEntries = false);

        void RemoveEntries(IReadOnlyList<ITableEntry> oldEntries);

        void ReplaceEntries(IReadOnlyList<ITableEntry> oldEntries, IReadOnlyList<ITableEntry> newEntries);

        void RemoveAllEntries();

        void AddSnapshot(ITableEntriesSnapshot newSnapshot, bool removeAllSnapshots = false);

        void RemoveSnapshot(ITableEntriesSnapshot oldSnapshot);

        void ReplaceSnapshot(ITableEntriesSnapshot oldSnapshot, ITableEntriesSnapshot newSnapshot);

        void RemoveAllSnapshots();

        void AddFactory(ITableEntriesSnapshotFactory newFactory, bool removeAllFactories = false);

        void RemoveFactory(ITableEntriesSnapshotFactory oldFactory);

        void ReplaceFactory(ITableEntriesSnapshotFactory oldFactory, ITableEntriesSnapshotFactory newFactory);

        void FactorySnapshotChanged(ITableEntriesSnapshotFactory factory);

        void RemoveAllFactories();
    }
}
