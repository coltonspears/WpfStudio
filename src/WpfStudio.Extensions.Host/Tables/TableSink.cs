using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// Keeps what a source has given a table. Sources call it from any thread.
/// </summary>
/// <param name="changed">Called after each change.</param>
internal sealed class TableSink(Action changed) : ITableDataSink
{
    private readonly Lock _gate = new();
    private readonly List<ITableEntry> _entries = [];
    private readonly List<ITableEntriesSnapshot> _snapshots = [];
    private readonly List<ITableEntriesSnapshotFactory> _factories = [];

    /// <inheritdoc/>
    public bool IsStable { get; set; } = true;

    /// <summary>
    /// What the source has now.
    /// </summary>
    /// <returns>The entries that say something.</returns>
    public IReadOnlyList<IdeProblem> Read()
    {
        lock (_gate)
        {
            return
            [
                .. _entries.Select(entry => EntryReader.Read(entry.TryGetValue)).OfType<IdeProblem>(),
                .. _snapshots.SelectMany(Read),
                .. _factories.SelectMany(factory => Read(factory.GetCurrentSnapshot()))
            ];
        }
    }

    /// <inheritdoc/>
    public void AddEntries(IReadOnlyList<ITableEntry> newEntries, bool removeAllEntries = false) => Change(_entries, [], newEntries, removeAllEntries);

    /// <inheritdoc/>
    public void RemoveEntries(IReadOnlyList<ITableEntry> oldEntries) => Change(_entries, oldEntries, [], isEmptied: false);

    /// <inheritdoc/>
    public void ReplaceEntries(IReadOnlyList<ITableEntry> oldEntries, IReadOnlyList<ITableEntry> newEntries) => Change(_entries, oldEntries, newEntries, isEmptied: false);

    /// <inheritdoc/>
    public void RemoveAllEntries() => Change(_entries, [], [], isEmptied: true);

    /// <inheritdoc/>
    public void AddSnapshot(ITableEntriesSnapshot newSnapshot, bool removeAllSnapshots = false) => Change(_snapshots, [], [newSnapshot], removeAllSnapshots);

    /// <inheritdoc/>
    public void RemoveSnapshot(ITableEntriesSnapshot oldSnapshot) => Change(_snapshots, [oldSnapshot], [], isEmptied: false);

    /// <inheritdoc/>
    public void ReplaceSnapshot(ITableEntriesSnapshot oldSnapshot, ITableEntriesSnapshot newSnapshot) => Change(_snapshots, [oldSnapshot], [newSnapshot], isEmptied: false);

    /// <inheritdoc/>
    public void RemoveAllSnapshots() => Change(_snapshots, [], [], isEmptied: true);

    /// <inheritdoc/>
    public void AddFactory(ITableEntriesSnapshotFactory newFactory, bool removeAllFactories = false) => Change(_factories, [], [newFactory], removeAllFactories);

    /// <inheritdoc/>
    public void RemoveFactory(ITableEntriesSnapshotFactory oldFactory) => Change(_factories, [oldFactory], [], isEmptied: false);

    /// <inheritdoc/>
    public void ReplaceFactory(ITableEntriesSnapshotFactory oldFactory, ITableEntriesSnapshotFactory newFactory) => Change(_factories, [oldFactory], [newFactory], isEmptied: false);

    /// <inheritdoc/>
    public void FactorySnapshotChanged(ITableEntriesSnapshotFactory factory) => changed();

    /// <inheritdoc/>
    public void RemoveAllFactories() => Change(_factories, [], [], isEmptied: true);

    private static IEnumerable<IdeProblem> Read(ITableEntriesSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            yield break;
        }

        for (var index = 0; index < snapshot.Count; index++)
        {
            if (EntryReader.Read((string key, out object? value) => snapshot.TryGetValue(index, key, out value)) is { } problem)
            {
                yield return problem;
            }
        }
    }

    private void Change<T>(List<T> items, IReadOnlyList<T> old, IReadOnlyList<T> added, bool isEmptied)
    {
        lock (_gate)
        {
            if (isEmptied)
            {
                items.Clear();
            }

            foreach (var item in old)
            {
                items.Remove(item);
            }

            items.AddRange(added);
        }

        changed();
    }
}
