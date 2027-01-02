using System;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// The rows of a source at one moment.
    /// </summary>
    public interface ITableEntriesSnapshot : IDisposable
    {
        int Count { get; }

        int VersionNumber { get; }

        int IndexOf(int currentIndex, ITableEntriesSnapshot newSnapshot);

        void StartCaching();

        void StopCaching();

        bool TryGetValue(int index, string keyName, out object content);
    }
}
