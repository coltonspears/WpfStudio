using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Designer;

/// <summary>What the designer needs from the shell to bring in the coding agent.</summary>
public interface IDesignerAgentHost
{
    /// <summary>Types a request for realistic sample values into the coding agent's prompt.</summary>
    Task AskAgentForSampleDataAsync(string viewPath);
}

/// <summary>The sample data panel: the situation the generated data stands for, and the project's own values.</summary>
public sealed partial class DesignerViewModel : ISampleDataHost
{
    public SampleDataViewModel SampleData => field ??= new(this);

    /// <summary>Whether the panel has anything to choose: a source preview with design-time values.</summary>
    public bool CanChooseSampleData => SupportsLivePreview && UseDesignTimeValues;

    string? ISampleDataHost.SampleViewPath => _document?.Path;
    string? ISampleDataHost.SampleProjectDirectory => ProjectDirectory;

    void ISampleDataHost.SampleDataChanged()
    {
        // Unlike a scenario, generated data runs nothing of the project, so it is drawn at once.
        if (_disposed || _document is null || !CanChooseSampleData) return;
        RenderAsync(debounce: false).Forget(ReportFault);
    }

    void ISampleDataHost.ReportStatus(string status) => Status = status;
    void ISampleDataHost.OpenFile(string path) => SourceRequested?.Invoke(new(path, 0, 0, 1, 1));
    Task ISampleDataHost.AskAgentForSampleDataAsync(string viewPath) =>
        _sourceHost is IDesignerAgentHost host ? host.AskAgentForSampleDataAsync(viewPath) : Task.CompletedTask;
}
