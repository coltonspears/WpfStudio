namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Rows at one moment: none, unless the class that derives from it has some.
    /// </summary>
    public class TableEntriesSnapshotBase : ITableEntriesSnapshot
    {
        public virtual int Count => 0;

        public virtual int VersionNumber => 0;

        public virtual void Dispose()
        {
        }

        public virtual int IndexOf(int currentIndex, ITableEntriesSnapshot newSnapshot) => -1;

        public virtual void StartCaching()
        {
        }

        public virtual void StopCaching()
        {
        }

        public virtual bool TryGetValue(int index, string keyName, out object content)
        {
            content = null;

            return false;
        }
    }
}
