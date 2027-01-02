using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.RpcContracts.ProgressReporting;

namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// Shows how far something is.
/// </summary>
public class ProgressReporter : IDisposable, IProgress<ProgressStatus>
{
    private readonly IProgressView _view;
    private readonly string _title;

    internal ProgressReporter(IProgressView view, string title)
    {
        _view = view;
        _title = title;
    }

    public CancellationToken CancellationToken => CancellationToken.None;

    public void Report(ProgressStatus value) => _view.Report(string.IsNullOrEmpty(value.Description) ? _title : $"{_title}: {value.Description}", value.PercentComplete);

    public void Dispose() => _view.Dispose();
}
