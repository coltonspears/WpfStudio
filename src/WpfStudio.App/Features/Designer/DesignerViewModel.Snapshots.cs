using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// Approve snapshot and Compare with snapshot: the view in the selected scenario, rendered in a preview process of its
/// own at the designer's artboard size and settings, kept as its approved look or compared with it. The designer's own
/// preview is not touched, so its selection and temporary property edits stay as they are.
/// </summary>
public sealed partial class DesignerViewModel
{
    /// <summary>The shell answers snapshot requests when it is the source host; a designer without one has no snapshots.</summary>
    private IViewSnapshotDesignerHost? SnapshotHost => _sourceHost as IViewSnapshotDesignerHost;

    [RelayCommand]
    private Task ApproveViewSnapshotAsync() => RunViewSnapshotAsync(
        "Rendering the view for its snapshot…",
        (host, source) => host.ApproveViewSnapshotAsync(source));

    [RelayCommand]
    private Task CompareWithViewSnapshotAsync() => RunViewSnapshotAsync(
        "Rendering the view to compare with its snapshot…",
        (host, source) => host.CompareWithViewSnapshotAsync(source));

    private async Task RunViewSnapshotAsync(
        string progress,
        Func<IViewSnapshotDesignerHost, ViewSnapshotSource, Task<string>> action)
    {
        if (SnapshotHost is not { } host || _disposed)
        {
            return;
        }

        if (CaptureViewSnapshot(out string? problem) is not { } source)
        {
            Status = problem!;
            return;
        }

        var document = _document;
        Status = progress;
        string result;
        try
        {
            result = await action(host, source);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            result = exception.Message;
        }

        if (!_disposed && ReferenceEquals(document, _document))
        {
            Status = result;
        }
    }

    /// <summary>The view as the designer would render it now: its text, project, artboard size, mode and selected scenario.</summary>
    internal ViewSnapshotSource? CaptureViewSnapshot(out string? problem)
    {
        problem = null;
        if (_document is not { } document)
        {
            problem = "Open a XAML view in the designer to approve or compare its snapshot.";
            return null;
        }

        if (string.IsNullOrWhiteSpace(ProjectDirectory))
        {
            problem = "Snapshots belong to a project. Open the view from a loaded project.";
            return null;
        }

        var scenario = Scenarios.Selected?.Configuration;
        if (scenario?.ViewFactory is not null && !IsCompiledPreview)
        {
            problem = "This scenario creates a view. Select Compiled mode first.";
            return null;
        }

        double width = Canvas.PreviewWidth;
        double height = Canvas.PreviewHeight;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 32 || height < 32 || width > 4096 || height > 4096)
        {
            problem = "Preview width and height must be between 32 and 4096.";
            return null;
        }

        var settings = new SnapshotSettings(
            scenario?.Name ?? SnapshotSettings.DefaultScenario,
            width,
            height,
            Canvas.AutoSize,
            Mode,
            string.IsNullOrWhiteSpace(ViewTypeName) ? null : ViewTypeName,
            string.IsNullOrWhiteSpace(ApplicationResourcePath) ? null : ApplicationResourcePath,
            UseDesignTimeValues,
            InferDesignData);
        return new(
            document.Path,
            document.Content,
            new(ProjectDirectory, AssemblyPath, _projectAssetsPath, _referenceResolver),
            settings,
            scenario,
            _symbols?.Paths);
    }
}
