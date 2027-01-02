using System;
using System.Collections.Generic;
using System.Windows;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// A table as the window shows it.
    /// </summary>
    public interface IWpfTableControl : IDisposable
    {
        IEnumerable<ITableEntryHandle> Entries { get; }

        [Support(ApiSupport.Partial, "The selection of the Problems pane isn't passed on.")]
        IEnumerable<ITableEntryHandle> SelectedEntries { get; set; }

        [Support(ApiSupport.Partial, "The selection of the Problems pane isn't passed on.")]
        ITableEntryHandle SelectedEntry { get; }

        ITableEntryHandle SelectedOrFirstEntry { get; }

        ITableManager Manager { get; }

        [Support(ApiSupport.Unsupported, "The Problems pane is WpfStudio's own.")]
        FrameworkElement Control { get; }

        void RefreshUI();

        [Support(ApiSupport.Unsupported, "Extensions can't select rows of the Problems pane.")]
        void SelectAll();

        [Support(ApiSupport.Unsupported, "Extensions can't select rows of the Problems pane.")]
        void UnselectAll();

        void SubscribeToDataSource(ITableDataSource source);

        void UnsubscribeFromDataSource(ITableDataSource source);
    }
}
