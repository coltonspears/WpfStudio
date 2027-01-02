namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// A source without rows, unless the class that derives from it has some.
    /// </summary>
    public class TableEntriesSnapshotFactoryBase : ITableEntriesSnapshotFactory
    {
        public static readonly ITableEntriesSnapshot EmptySnapshot = new TableEntriesSnapshotBase();

        public virtual int CurrentVersionNumber => 0;

        public virtual void Dispose()
        {
        }

        public virtual ITableEntriesSnapshot GetCurrentSnapshot() => EmptySnapshot;

        public virtual ITableEntriesSnapshot GetSnapshot(int versionNumber) => versionNumber == CurrentVersionNumber ? GetCurrentSnapshot() : null;
    }
}
