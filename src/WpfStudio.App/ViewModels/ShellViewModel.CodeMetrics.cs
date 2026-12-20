using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.CodeMetrics;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Code > Code metrics… as the shell serves it. Nothing here runs at startup or when a solution loads: the overlay measures
/// only when the user presses Calculate, and reads Git only while its Hotspots tab is open.
/// </summary>
public sealed partial class ShellViewModel : ICodeMetricHost
{
    private WorkspaceStateStore<CodeMetricThresholds>? _codeMetricThresholds;

    public CodeMetricsViewModel CodeMetrics => field ??= CreateCodeMetrics();

    private CodeMetricsViewModel CreateCodeMetrics()
    {
        var metrics = new CodeMetricsViewModel(this);
        Messenger.Register<CodeMetricsViewModel, WorkspaceChangedMessage>(metrics, static (recipient, message) => recipient.WorkspaceChanged(message.Workspace));
        return metrics;
    }

    /// <summary>Code > Code metrics…: opens the overlay on the solution; Calculate measures.</summary>
    [RelayCommand]
    private Task ShowCodeMetricsAsync() => CodeMetrics.OpenCommand.ExecuteAsync(null);

    /// <summary>The thresholds, kept per workspace in the profile, never in the repository.</summary>
    private WorkspaceStateStore<CodeMetricThresholds> CodeMetricThresholdStore => _codeMetricThresholds ??= new("code-metric-thresholds", _paths.DataDirectory);

    WorkspaceSnapshot? ICodeMetricHost.Workspace => Workspace;
    string? ICodeMetricHost.ActiveCSharpFile => ActiveDocument is { IsCSharp: true } editor ? editor.State.Path : null;
    CancellationToken ICodeMetricHost.Lifetime => _lifetime.Token;

    async Task ICodeMetricHost.SyncEditorsAsync(CancellationToken token)
    {
        foreach (var document in Documents.Where(document => document.IsCSharp).ToArray()) await document.SyncAsync(token);
    }

    Task<CodeMetricsResult> ICodeMetricHost.GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken token) => _workspace.GetCodeMetricsAsync(request, token);
    Task<CodeMetricHistoryRead> ICodeMetricHost.ReadChangeHistoryAsync(string workspacePath, DateTimeOffset? since, CancellationToken token) => Features.GitService.ReadChangeHistoryAsync(workspacePath, since, token);
    Task ICodeMetricHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    bool ICodeMetricHost.CopyText(string text) => _clipboard.TrySetText(text);
    Task<string?> ICodeMetricHost.PickCsvPathAsync(string suggestedFileName) => _files.SaveFileAsync("Save code metrics as CSV", "CSV (*.csv)|*.csv", suggestedFileName);

    async Task<CodeMetricThresholds?> ICodeMetricHost.LoadThresholdsAsync(string workspacePath, CancellationToken token) =>
        (await CodeMetricThresholdStore.LoadAsync(workspacePath, token)).FirstOrDefault();

    void ICodeMetricHost.SaveThresholds(string workspacePath, CodeMetricThresholds thresholds) =>
        CodeMetricThresholdStore.SaveAsync(workspacePath, [thresholds], _lifetime.Token).Forget(ReportBackgroundFault);

    void ICodeMetricHost.ReportStatus(string status) => Status = status;

    void ICodeMetricHost.OverlayChanged(bool open)
    {
        if (open) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
    }

    DateTimeOffset ICodeMetricHost.Now => DateTimeOffset.Now;
    TimeZoneInfo ICodeMetricHost.TimeZone => TimeZoneInfo.Local;
}
