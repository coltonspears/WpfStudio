using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Finds the tables of the window.
    /// </summary>
    public interface ITableManagerProvider
    {
        [Support(ApiSupport.Partial, "Only what is in the Error List is shown. Entries for other tables are taken, but appear nowhere.")]
        ITableManager GetTableManager(string identifier);
    }
}
