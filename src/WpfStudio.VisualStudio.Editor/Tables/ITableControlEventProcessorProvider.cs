using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Makes handlers for the entries of a table.
    /// </summary>
    [Support(ApiSupport.Unsupported, "Problems of extensions stand in WpfStudio's own pane, which handles clicks and keys itself.")]
    public interface ITableControlEventProcessorProvider
    {
        ITableControlEventProcessor GetAssociatedEventProcessor(IWpfTableControl tableControl);
    }
}
