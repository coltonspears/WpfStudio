using System;
using System.Collections.Generic;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// A table of entries that come from several sources, such as the Error List.
    /// </summary>
    public interface ITableManager
    {
        event EventHandler SourcesChanged;

        string Identifier { get; }

        IReadOnlyList<ITableDataSource> Sources { get; }

        bool AddSource(ITableDataSource source, params string[] columns);

        bool AddSource(ITableDataSource source, IReadOnlyCollection<string> columns);

        bool RemoveSource(ITableDataSource source);

        IReadOnlyList<string> GetColumnsForSources(IEnumerable<ITableDataSource> sources);
    }
}
