using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.Features.Inspection;

public sealed partial class InspectionViewModel
{
    private long _captureEpoch;
    /// <summary>The review of the last capture. It outlives the selection and the session: the data was copied when it was captured.</summary>
    public LiveDataCaptureViewModel DataCapture { get; } = new();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CaptureAsPreviewDataCommand))] public partial bool IsCapturingData { get; set; }

    private bool CanCaptureAsPreviewData() => !_disposed && !IsCapturingData && IsConnected && !IsPaused && SelectedNode is not null
        && _host is ILiveDataCaptureHost && _session?.Hello?.Capabilities.Contains("data-capture") == true;

    /// <summary>Live XAML > Capture as preview data…: reads the selected element's DataContext from the running application and opens the review.</summary>
    [RelayCommand(CanExecute = nameof(CanCaptureAsPreviewData))]
    private async Task CaptureAsPreviewDataAsync()
    {
        if (!CanCaptureAsPreviewData() || _session is not { } session || SelectedNode is not { } selected || _host is not ILiveDataCaptureHost host) return;
        var generation = _generation; var epoch = ++_captureEpoch; var revision = _revision; var id = selected.Node.Id;
        bool Current() => generation == _generation && epoch == _captureEpoch && !_disposed;
        IsCapturingData = true;
        Status = "Capturing the selected element's data…";
        try
        {
            var token = _poll?.Token ?? default;
            var capture = await session.CaptureDataAsync(new(revision, id), token);
            if (!Current()) return;
            if (!capture.Available) { Status = capture.Status ?? "The data could not be captured. Refresh the tree and try again."; return; }
            if (capture.Root is null or { Kind: LiveDataKinds.Null }) { Status = "The selected element's DataContext is null, so there is no data to capture."; return; }
            var (targets, problem) = await host.FindLiveDataTargetsAsync(capture.ViewTypes ?? [], capture.Root.Type, token);
            if (!Current()) return;
            DataCapture.Open(capture, targets, problem, host);
            Status = "Review the captured data, then save it as the view's preview data.";
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (Current()) Status = "The data could not be captured: " + exception.Message; }
        finally { if (epoch == _captureEpoch) IsCapturingData = false; }
    }

    /// <summary>Called with the source state, which follows every change of selection, connection and debugger pause.</summary>
    private void RefreshCaptureState() => CaptureAsPreviewDataCommand.NotifyCanExecuteChanged();
}
