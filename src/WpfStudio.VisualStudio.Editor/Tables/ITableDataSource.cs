using System;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Has entries for a table.
    /// </summary>
    public interface ITableDataSource
    {
        string SourceTypeIdentifier { get; }

        string Identifier { get; }

        string DisplayName { get; }

        IDisposable Subscribe(ITableDataSink sink);
    }
}
