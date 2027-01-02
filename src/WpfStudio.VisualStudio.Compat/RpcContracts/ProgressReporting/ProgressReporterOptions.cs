using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.RpcContracts.ProgressReporting;

/// <summary>
/// What the user can do while something takes a while.
/// </summary>
public class ProgressReporterOptions
{
    [Support(ApiSupport.Partial, "The work can't be cancelled from the status bar.")]
    public ProgressReporterOptions(bool isWorkCancellable)
    {
        IsWorkCancellable = isWorkCancellable;
    }

    public bool IsWorkCancellable { get; }
}
