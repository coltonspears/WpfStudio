using System.Collections.Concurrent;
using System.IO;
using System.Xml;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Wpf;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The custom tools that the projects of the window name.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="workspace">The open solution.</param>
public sealed class IdeCustomTools(ShellViewModel shell, IIdeWorkspace workspace) : IIdeCustomTools
{
    private static readonly string[] Compiled = [".cs", ".vb"];

    private readonly ConcurrentDictionary<string, ReadProject> _read = new(StringComparer.OrdinalIgnoreCase);

    private ISolutionExplorerFileHost Files => shell;

    /// <inheritdoc/>
    public CustomTool Find(string project, string file)
    {
        var read = Read(project);
        var item = read?.Items?.Find(file);

        return new CustomTool(item?.Tool, item?.Namespace ?? NamespaceOf(project, read?.Text ?? "", file), item?.LastOutput);
    }

    /// <inheritdoc/>
    public Task SetAsync(string project, string file, string? tool) =>
        ChangeAsync(project, text => new CustomToolItems(project, text).SetTool(file, KindOf(project, file), tool), $"Custom tool of {Path.GetFileName(file)}");

    /// <inheritdoc/>
    public async Task AddOutputAsync(string project, string file, string output)
    {
        var isListed = workspace.Solution?.ProjectOf(project)?.IsSdkStyle == false;
        if (isListed)
        {
            await workspace.AddFilesAsync(project, [output]);
        }

        var kind = Compiled.Contains(Path.GetExtension(output), StringComparer.OrdinalIgnoreCase) ? "Compile" : "None";
        await ChangeAsync(project, text => new CustomToolItems(project, text).SetOutput(file, output, kind), $"Add {Path.GetFileName(output)}");
    }

    private static string NamespaceOf(string project, string text, string file)
    {
        var described = ResxProject.Read(project, text, file);

        return ResxClassGenerator.NamespaceFor(described.RootNamespace, described.Directory, file);
    }

    private string KindOf(string project, string file) =>
        workspace.Solution?.ProjectOf(project)?.Files.FirstOrDefault(item => item.Path.Equals(file, StringComparison.OrdinalIgnoreCase))?.Kind is { Length: > 0 } kind
            ? kind
            : ProjectFileEditor.ItemTypeFor(file);

    // It is asked for each file that is saved and each menu that opens, so a project is only read again after it has changed.
    private ReadProject? Read(string project)
    {
        try
        {
            var time = File.GetLastWriteTimeUtc(project);
            if (_read.TryGetValue(project, out var known) && known.Time == time)
            {
                return known;
            }

            var text = File.ReadAllText(project);

            return _read[project] = new ReadProject(time, text, new CustomToolItems(project, text));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    // The user sees what is to be written into a project file before it is written.
    private async Task ChangeAsync(string project, Func<string, FileChange?> change, string title)
    {
        if (change(await Files.ReadProjectFileAsync(project)) is { } edit
            && await Files.ReviewAndApplyAsync(title, [edit], "A custom tool makes another file from this one whenever it is saved.", save: true))
        {
            workspace.Refresh();
        }
    }

    private sealed record ReadProject(DateTime Time, string Text, CustomToolItems Items);
}
