using System.ComponentModel;
using Microsoft.VisualStudio.Shell.TableControl;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell
{
    /// <summary>
    /// The Error List.
    /// </summary>
    public interface IErrorList : INotifyPropertyChanged
    {
        [Support(ApiSupport.Partial, "Always says yes.")]
        bool AreBuildErrorSourceEntriesShown { get; }

        [Support(ApiSupport.Partial, "Always says yes.")]
        bool AreErrorsShown { get; }

        [Support(ApiSupport.Partial, "Always says yes.")]
        bool AreMessagesShown { get; }

        [Support(ApiSupport.Partial, "Always says yes.")]
        bool AreOtherErrorSourceEntriesShown { get; }

        [Support(ApiSupport.Partial, "Always says yes.")]
        bool AreWarningsShown { get; }

        IWpfTableControl TableControl { get; }
    }
}
