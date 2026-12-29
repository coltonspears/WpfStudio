using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

public sealed partial class ShellViewModel
{
    // The projects of each XAML file, read once per project model: this is asked for every open file at each batch of changed files.
    private (WorkspaceSnapshot Workspace, Dictionary<string, WorkspaceProject[]> Projects)? _xamlOwners;

    private IReadOnlyList<WorkspaceProject> XamlOwnersOf(string path)
    {
        if (Workspace is not { } workspace) return [];
        if (_xamlOwners is not { } owners || !ReferenceEquals(owners.Workspace, workspace))
        {
            owners = (workspace, workspace.Projects
                .SelectMany(project => project.Files
                    .Where(file => !file.IsGenerated && file.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                    .Select(file => (file.Path, Project: project)))
                .GroupBy(entry => entry.Path, entry => entry.Project, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Distinct(ReferenceEqualityComparer.Instance).Cast<WorkspaceProject>().ToArray(), StringComparer.OrdinalIgnoreCase));
            _xamlOwners = owners;
        }
        return owners.Projects.GetValueOrDefault(path) ?? [];
    }

    private void ConfigureXamlContext(EditorViewModel editor)
    {
        editor.SetXamlContextUnavailable(XamlAnalysis.ProjectReloadRequired
            ? RefreshesProjectModel ? "Project files changed. Refreshing the project model…" : "Project files changed. Reload the workspace to refresh XAML types."
            : XamlAnalysis.ProjectTypesPending ? "Checking changed project source files…" : null);
        editor.SetXamlProjects(XamlOwnersOf(editor.State.Path));
    }

    private void RefreshXamlContexts()
    {
        foreach (var editor in Documents.Where(document => document.IsXaml)) ConfigureXamlContext(editor);
    }

    private static void SelectXamlDiagnosticContext(EditorViewModel editor, WorkspaceDiagnostic diagnostic)
    {
        if (!editor.IsXaml || diagnostic.ProjectPath is null) return;
        // A project path that identifies more than one evaluated context remains
        // ambiguous. Do not choose a framework based on list order.
        var choices = editor.XamlProjects.Where(project => project.ProjectPath.Equals(diagnostic.ProjectPath,
            StringComparison.OrdinalIgnoreCase)).ToArray();
        editor.XamlProject = choices.Length == 1 ? choices[0] : null;
    }
}
