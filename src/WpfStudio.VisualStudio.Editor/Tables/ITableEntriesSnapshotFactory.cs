using System;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Has the rows of a source as they are now.
    /// </summary>
    public interface ITableEntriesSnapshotFactory : IDisposable
    {
        int CurrentVersionNumber { get; }

        ITableEntriesSnapshot GetCurrentSnapshot();

        ITableEntriesSnapshot GetSnapshot(int versionNumber);
    }
}
