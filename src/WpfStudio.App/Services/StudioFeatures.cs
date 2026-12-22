using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.DevOps;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.Packages;
using WpfStudio.Contracts;

namespace WpfStudio.App.Services;

/// <summary>What the optional tools need from the shell when they change workspace files.</summary>
public interface IWorkspaceMutationHost
{
    /// <summary>
    /// Saves every open document before a tool rewrites project files; false when the user cancelled. Throws while a
    /// build, debug session or change review is in progress.
    /// </summary>
    Task<bool> SaveBeforeMutationAsync();
    /// <summary>A tool changed workspace files (a package install, a checkout): re-check open files and reload the project model.</summary>
    Task WorkspaceChangedAsync();
    /// <summary>Shows a tool's proposed file changes in the change review; true when the user applies them. The tool writes them itself.</summary>
    Task<bool> ReviewChangesAsync(string title, IReadOnlyList<WpfStudio.Core.Documents.FileChange> changes, string warnings);
    /// <summary>A sentence for the status bar from a tool working in the background.</summary>
    void ReportStatus(string status);
}

/// <summary>Everything the optional tools ask of the shell. They reach it only through <see cref="StudioFeatures"/>.</summary>
public interface IStudioToolsHost : IWorkspaceMutationHost, ICodingAgentHost
{
    void OpenFile(string path);
    /// <summary>Opens a file at a one-based line and column, as going to a definition does.</summary>
    void OpenFileAt(string path, int line, int column) => OpenFile(path);
    /// <summary>A commit, checkout or merge changed the repository.</summary>
    void GitRepositoryChanged();
    /// <summary>A Git operation rewrote working files.</summary>
    void GitWorkspaceFilesChanged();
    /// <summary>Brings the DevOps workbench forward, loading the Git repository it follows if that has not happened yet.</summary>
    void ShowDevOps();

    /// <summary>Runs dotnet with these arguments in a new Terminal tab, where the user can answer it (a package source's sign-in).</summary>
    Task RunDotNetInTerminalAsync(string title, string workingDirectory, IReadOnlyList<string> arguments) =>
        throw new NotSupportedException("The terminal cannot run commands here. Run the command yourself.");
}

/// <summary>Composition and workspace coordination for optional tools.</summary>
public sealed class StudioFeatures : IDisposable
{
    private readonly IMessenger _messenger;
    private IStudioToolsHost? _host;
    private bool _disposed;

    public StudioFeatures(INuGetPackageService packages, GitService git, CodingAgentsViewModel codingAgents, ApiClientViewModel apiClient, IUserDialogService dialogs, IDesktopService desktop, IMessenger messenger,
        IDevOpsCredentials devOpsCredentials, DevOpsProviderFactory devOpsProviders, IClipboardService clipboard)
    {
        _messenger = messenger;
        CodingAgents = codingAgents;
        ApiClient = apiClient;
        GitService = git;
        Packages = new(
            packages,
            dialogs,
            () => Git?.IsBusy == true ? Task.FromException<bool>(new InvalidOperationException("Wait for the Git operation to finish.")) : Host.SaveBeforeMutationAsync(),
            () => Host.WorkspaceChangedAsync(),
            (title, changes, warnings) => Host.ReviewChangesAsync(title, changes, warnings),
            desktop,
            messenger: messenger);
        messenger.Register<StudioFeatures, PackageStatusReportedMessage>(this, static (features, message) =>
        {
            if (ReferenceEquals(message.Source, features.Packages))
            {
                features._host?.ReportStatus(message.Status);
            }
        });
        Packages.RunInTerminal = (title, directory, arguments) => Host.RunDotNetInTerminalAsync(title, directory, arguments);
        Git = new(
            git,
            desktop,
            _ => Packages.IsBusy ? Task.FromException<bool>(new InvalidOperationException("Wait for the package operation to finish.")) : Host.SaveBeforeMutationAsync(),
            messenger: messenger)
        {
            AutoSelect = true,
            Dialogs = dialogs,
        };
        Git.OpenFileRequested += path => _host?.OpenFile(path);
        Git.RepositoryChanged += () => _host?.GitRepositoryChanged();
        Git.WorkspaceFilesChanged += () => _host?.GitWorkspaceFilesChanged();
        DevOps = new(Git, git, devOpsCredentials, devOpsProviders, desktop, dialogs, clipboard);
        DevOps.ShowRequested += () => _host?.ShowDevOps();
        apiClient.Attach(path => _host?.OpenFile(path), (path, line, column) => _host?.OpenFileAt(path, line, column));
        messenger.Register<StudioFeatures, WorkspaceChangedMessage>(this, static (features, message) =>
        {
            features.Packages.SetWorkspace(message.Workspace);
            features.ApiClient.SetWorkspace(message.Workspace);
        });
    }

    private IStudioToolsHost Host => _host ?? throw new InvalidOperationException("The shell has not attached to the workspace tools yet.");

    /// <summary>Connects the tools to the shell that owns the documents and the project model; the shell calls this once.</summary>
    public void Attach(IStudioToolsHost host)
    {
        _host = host;
        CodingAgents.Attach(host);
    }

    public PackagesViewModel Packages { get; }
    public GitViewModel Git { get; }
    /// <summary>Pull requests, work items and pipelines of the Git pane's repository on Azure DevOps or GitHub.</summary>
    public DevOpsViewModel DevOps { get; }
    /// <summary>The Git CLI boundary shared by the Git pane and editors (change margin and blame).</summary>
    public GitService GitService { get; }
    /// <summary>The Agents pane. The container disposes it, which ends every agent session.</summary>
    public CodingAgentsViewModel CodingAgents { get; }
    /// <summary>The API client and model generator. The container disposes it, saving its open tabs.</summary>
    public ApiClientViewModel ApiClient { get; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _messenger.UnregisterAll(this);
        _host = null;
        DevOps.Dispose();
        Packages.Dispose();
        Git.Dispose();
    }
}
