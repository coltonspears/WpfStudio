using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Publish;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Projects.Publish;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>Runs a publish for the Publish dialog; tests put a fake in its place, so no test runs a real <c>dotnet publish</c>.</summary>
public interface IPublishRunner
{
    Task<BuildResult> PublishAsync(string projectPath, IReadOnlyList<string> arguments, IProgress<BuildOutputEvent> progress, CancellationToken cancellationToken);
}

/// <summary>Publishes through the build service, so a publish runs and reports the way a build does.</summary>
internal sealed class BuildServicePublishRunner(BuildService build) : IPublishRunner
{
    public Task<BuildResult> PublishAsync(string projectPath, IReadOnlyList<string> arguments, IProgress<BuildOutputEvent> progress, CancellationToken cancellationToken) =>
        build.PublishAsync(projectPath, arguments, progress, cancellationToken);
}

/// <summary>
/// Build > Publish: the overlay is created the first time the window binds to it. The shell answers its questions and runs the
/// publish under the same operation gate as a build, saving documents first and sending output to the Output pane and errors
/// and warnings to Problems.
/// </summary>
public sealed partial class ShellViewModel : IPublishHost
{
    private PublishViewModel? _publish;
    private WorkspaceStateStore<PublishHistoryRecord>? _publishHistory;
    private IPublishRunner? _publishRunner;

    /// <summary>Created when the window first binds to it; it holds nothing until opened.</summary>
    public PublishViewModel Publish => _publish ??= CreatePublish();

    /// <summary>What runs a publish; a test replaces it before opening the dialog.</summary>
    internal IPublishRunner PublishRunner
    {
        get => _publishRunner ??= new BuildServicePublishRunner(_build);
        set => _publishRunner = value;
    }

    private WorkspaceStateStore<PublishHistoryRecord> PublishHistory => _publishHistory ??= new("publish-history", _paths.DataDirectory);

    private PublishViewModel CreatePublish()
    {
        var publish = new PublishViewModel(this, _dialogs, _files, _desktop, _clipboard);
        // The designer's native preview would cover the overlay; while it is open the flag is held, as for project properties.
        publish.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PublishViewModel.IsOpen)) return;
            if (publish.IsOpen) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
        };
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && publish.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        PropertyChanged += PublishHostChanged;
        var shownWorkspace = Workspace?.Path;
        Messenger.Register<PublishViewModel, WorkspaceChangedMessage>(publish, (recipient, message) =>
        {
            if (message.Workspace?.Path is { } path && string.Equals(path, shownWorkspace, StringComparison.OrdinalIgnoreCase)) return;
            shownWorkspace = message.Workspace?.Path;
            recipient.WorkspaceClosed();
        });
        return publish;
    }

    private void PublishHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsBusy)) _publish?.HostBusyChanged();
    }

    /// <summary>Publish the project of the active document, else the startup project.</summary>
    [RelayCommand]
    private Task OpenPublishAsync() => GuardAsync(() => Workspace is null ? NoWorkspaceToPublish() : Publish.OpenAsync(ActiveDocumentProject() ?? StartupProject?.ProjectPath));

    private Task NoWorkspaceToPublish()
    {
        Status = "Open a solution or project to publish it";
        return Task.CompletedTask;
    }

    IReadOnlyList<WorkspaceProject> IPublishHost.WorkspaceProjects => [.. Projects];
    WorkspaceProject? IPublishHost.StartupProject => StartupProject;
    IReadOnlyList<string> IPublishHost.Configurations => [.. Configurations];
    bool IPublishHost.IsBusy => IsBusy;

    IReadOnlyList<string> IPublishHost.GuardedFolders =>
    [
        .. Workspace?.Path is { } workspace && Path.GetDirectoryName(Path.GetFullPath(workspace)) is { } folder ? [folder] : Array.Empty<string>(),
        .. PublishFolderSafety.SystemFolders(),
        _paths.DataDirectory,
    ];

    async Task<IReadOnlyList<PublishHistoryRecord>> IPublishHost.LoadHistoryAsync(CancellationToken cancellationToken) =>
        Workspace?.Path is { } workspace ? await PublishHistory.LoadAsync(workspace, cancellationToken) : [];

    Task IPublishHost.SaveHistoryAsync(IReadOnlyList<PublishHistoryRecord> records) =>
        Workspace?.Path is { } workspace ? PublishHistory.SaveAsync(workspace, records, _lifetime.Token) : Task.CompletedTask;

    async Task<BuildResult?> IPublishHost.PublishAsync(PublishRunRequest request, CancellationToken cancel)
    {
        if (Workspace is null)
        {
            Status = "Open a solution or project to publish it";
            return null;
        }
        if (WorkspaceLifecycle.TryEnter(cancel) is not { } lease)
        {
            Status = "Wait for the current workspace operation to finish, then publish";
            return null;
        }
        try
        {
            if (!await DocumentSessions.SaveAllDocumentsAsync()) return null;
            if (!await request.BeforeRunAsync(lease.Token)) return null;
            ToolRequested?.Invoke(Workbenches.Output);
            Output = "";
            AppendOutput(request.CommandLine);
            Status = request.Label + "…";
            using var progress = BuildAndLaunch.CreateBuildProgress();
            BuildResult result;
            try
            {
                result = await PublishRunner.PublishAsync(request.ProjectPath, request.Arguments, progress, lease.Token);
            }
            finally
            {
                progress.Flush();
            }
            Status = result.Cancelled ? "Cancelled" : result.ExitCode == 0 ? request.Label + " succeeded" : request.Label + $" failed (exit {result.ExitCode})";
            return result;
        }
        catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
        {
            Status = "Cancelled";
            return new BuildResult(-1, true, []);
        }
        finally
        {
            WorkspaceLifecycle.EndOperation(lease);
        }
    }

    async Task IPublishHost.ProfileWrittenAsync(string path)
    {
        // An editor that shows the profile, without edits of its own, shows what is on disk now.
        if (_store.Find(path) is not { IsDirty: false } document) return;
        await _store.ReloadAsync(document, _lifetime.Token);
        if (Documents.FirstOrDefault(editor => ReferenceEquals(editor.State, document)) is { } editor) ExternalChanges.Forget(editor);
    }

    void IPublishHost.ShowProblems() => ToolRequested?.Invoke(Workbenches.Problems);
}
