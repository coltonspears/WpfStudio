using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.EfMigrations;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Publish;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools > EF Core migrations… as the shell serves it. The window's model is created when the menu first binds to it and does
/// nothing until it opens; its commands run <c>dotnet ef</c> under the same operation gate as a build, after saving the open
/// documents, with their output in the Output pane under "EF Core".
/// </summary>
public sealed partial class ShellViewModel : IEfMigrationsHost
{
    private const string EfMigrationsOutputSource = "EF Core: ";

    public EfMigrationsViewModel EfMigrations => field ??= CreateEfMigrations();

    /// <summary>What runs the tool. The window's tests stand in for the whole host, so none of them runs the real <c>dotnet ef</c>.</summary>
    private IEfMigrationsRunner EfMigrationsRunner => field ??= new EfMigrationsService();

    private EfMigrationsViewModel CreateEfMigrations()
    {
        var migrations = new EfMigrationsViewModel(this);
        // The designer's native preview would cover the window; while it is open the flag is held, as for Publish.
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && migrations.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        Messenger.Register<EfMigrationsViewModel, WorkspaceChangedMessage>(migrations, static (recipient, message) => recipient.WorkspaceChanged(message.Workspace?.Path));
        return migrations;
    }

    /// <summary>Tools > EF Core migrations…: opens on the active document's project when it uses EF Core.</summary>
    [RelayCommand]
    private Task OpenEfMigrationsAsync() => GuardAsync(async () =>
    {
        if (Workspace is null)
        {
            Status = "Open a solution to manage its EF Core migrations";
            return;
        }
        await EfMigrations.OpenAsync(ActiveDocumentProject());
    });

    string? IEfMigrationsHost.WorkspacePath => Workspace?.Path;
    IReadOnlyList<WorkspaceProject> IEfMigrationsHost.WorkspaceProjects => [.. Projects];
    WorkspaceProject? IEfMigrationsHost.StartupProject => StartupProject;
    string? IEfMigrationsHost.ActiveDocumentProject => ActiveDocumentProject();
    IReadOnlyList<string> IEfMigrationsHost.Configurations => [.. Configurations];
    string IEfMigrationsHost.Configuration => Configuration;

    async Task<IReadOnlyList<string>> IEfMigrationsHost.TargetFrameworksAsync(WorkspaceProject project, CancellationToken cancellationToken)
    {
        // The build bar evaluated the startup project's frameworks; any other project's are read from its project file.
        if (string.Equals(project.ProjectPath, StartupProject?.ProjectPath, StringComparison.OrdinalIgnoreCase) && TargetFrameworks.Count > 0) return [.. TargetFrameworks];
        try
        {
            var facts = await Task.Run(() => PublishProjectFacts.Read(project.ProjectPath), cancellationToken);
            if (facts.TargetFrameworks.Count > 0) return facts.TargetFrameworks;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException) { }
        return project.TargetFramework is { } own ? [own] : [];
    }

    async Task<EfMigrationsRun?> IEfMigrationsHost.RunAsync(EfMigrationsCommand command, CancellationToken cancel)
    {
        OperationGate.Lease? lease = null;
        if (command.Exclusive)
        {
            // dotnet ef builds the startup project: never at the same time as a build of the shell's own.
            if (WorkspaceLifecycle.TryEnter(cancel) is not { } entered)
            {
                Status = "Wait for the current workspace operation to finish, then try again";
                return null;
            }
            lease = entered;
        }
        try
        {
            if (lease is not null && !await DocumentSessions.SaveAllDocumentsAsync()) return null;
            AppendOutput(EfMigrationsOutputSource + command.CommandLine);
            Status = command.Label + "…";
            using var progress = new BufferedBuildProgress(_dispatcher, batch => AppendOutput(string.Join(Environment.NewLine, batch.Select(line => EfMigrationsOutputSource + line.Text))));
            EfMigrationsRun run;
            try
            {
                run = await EfMigrationsRunner.RunAsync(command, line => progress.Report(new BuildOutputEvent(line)), lease?.Token ?? cancel);
            }
            finally
            {
                progress.Flush();
            }
            Status = run.Cancelled ? "Cancelled" : run.Succeeded ? command.Label + " finished" : command.Label + $" failed (exit {run.ExitCode})";
            return run;
        }
        catch (OperationCanceledException) when ((lease?.Token ?? cancel).IsCancellationRequested)
        {
            Status = "Cancelled";
            return new EfMigrationsRun(-1, true, "");
        }
        finally
        {
            if (lease is not null) WorkspaceLifecycle.EndOperation(lease);
        }
    }

    Task<string?> IEfMigrationsHost.PickScriptPathAsync(string suggestedPath) => _files.SaveFileAsync("Save the SQL script", "SQL scripts (*.sql)|*.sql|All files (*.*)|*.*", suggestedPath);
    Task<bool> IEfMigrationsHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    Task IEfMigrationsHost.OpenFileAsync(string path) => OpenDocumentAsync(path);
    void IEfMigrationsHost.ShowOutput() => ToolRequested?.Invoke(Workbenches.Output);

    void IEfMigrationsHost.OverlayChanged(bool open)
    {
        if (open) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
    }
}
