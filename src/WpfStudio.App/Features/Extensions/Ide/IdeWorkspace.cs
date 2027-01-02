using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The open solution, for extensions.
/// </summary>
public sealed class IdeWorkspace : ObservableRecipient, IIdeWorkspace, IRecipient<WorkspaceChangedMessage>
{
    private readonly ShellViewModel _shell;

    /// <summary>
    /// Creates the description of what is open now.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="messenger">Tells when another solution is open.</param>
    public IdeWorkspace(ShellViewModel shell, IMessenger messenger)
        : base(messenger)
    {
        _shell = shell;
        Solution = IdeSolutions.Of(shell.Workspace);
        IsActive = true;
    }

    /// <inheritdoc/>
    public IdeSolution? Solution { get; private set; }

    /// <inheritdoc/>
    public string Configuration => _shell.Configuration;

    /// <inheritdoc/>
    public IReadOnlyList<string> Configurations => _shell.Configurations;

    /// <inheritdoc/>
    public string? StartupProject => _shell.StartupProject?.ProjectPath;

    /// <inheritdoc/>
    public string? SelectedPath => _shell.Explorer.SelectedNode?.Path;

    private ISolutionExplorerFileHost Files => _shell;

    /// <inheritdoc/>
    public void Receive(WorkspaceChangedMessage message)
    {
        var before = Solution;
        Solution = IdeSolutions.Of(message.Workspace);
        Messenger.Send(new SolutionChangedMessage(before, Solution));
    }

    /// <inheritdoc/>
    public Task OpenAsync(string path) => _shell.LoadWorkspaceAsync(path);

    /// <inheritdoc/>
    public Task CloseAsync() => _shell.CloseWorkspaceAsync();

    /// <inheritdoc/>
    public void Start(string project) =>
        _shell.StartupProject = _shell.Projects.FirstOrDefault(item => item.ProjectPath.Equals(project, StringComparison.OrdinalIgnoreCase)) ?? _shell.StartupProject;

    /// <inheritdoc/>
    public void Configure(string configuration) =>
        _shell.Configuration = _shell.Configurations.FirstOrDefault(item => item.Equals(configuration, StringComparison.OrdinalIgnoreCase)) ?? _shell.Configuration;

    /// <inheritdoc/>
    public Task<bool> AddFilesAsync(string project, IReadOnlyList<string> files) =>
        ChangeAsync(project, editor => editor.AddItems(files, everyFile: Solution?.ProjectOf(project)?.IsSdkStyle == false), $"Add {NamesOf(files)}");

    /// <inheritdoc/>
    public async Task AddProjectsAsync(IReadOnlyList<string> projects)
    {
        var solution = Files.WorkspacePath is { } path && DotNetCommands.IsSolution(path)
            ? path
            : throw new InvalidOperationException("Projects can only be added to a solution. Open a .sln or .slnx file first.");

        // The command line writes the file, and would take edits with it that are only in the editor.
        if (Files.IsDocumentModified(solution))
        {
            throw new InvalidOperationException($"{System.IO.Path.GetFileName(solution)} has unsaved edits. Save or undo them first.");
        }

        foreach (var project in projects)
        {
            await Files.RunDotNetAsync($"Add {System.IO.Path.GetFileNameWithoutExtension(project)} to the solution", DotNetCommands.AddToSolution(solution, project), System.IO.Path.GetDirectoryName(solution) ?? "");
        }

        await Files.ReloadWorkspaceAsync();
    }

    /// <inheritdoc/>
    public Task RemoveFilesAsync(string project, IReadOnlyList<string> files) =>
        ChangeAsync(project, editor => editor.RemoveItems(files), $"Remove {NamesOf(files)}");

    /// <inheritdoc/>
    public void Refresh() => Files.ProjectFilesChanged("An extension changed files of the solution");

    private static string NamesOf(IReadOnlyList<string> files) => string.Join(", ", files.Select(System.IO.Path.GetFileName));

    // The user sees what an extension wants to write into a project file before it is written.
    private async Task<bool> ChangeAsync(string project, Func<ProjectFileEditor, FileChange?> change, string title)
    {
        var editor = new ProjectFileEditor(project, await Files.ReadProjectFileAsync(project));
        var isMade = change(editor) is not { } edit || await Files.ReviewAndApplyAsync(title, [edit], "An extension asked for this change.", save: true);
        Refresh();

        return isMade;
    }
}
