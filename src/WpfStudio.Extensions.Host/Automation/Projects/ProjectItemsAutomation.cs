using System.IO;
using EnvDTE;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// The files and folders in a project or folder.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="owner">The project's automation object.</param>
/// <param name="project">The project.</param>
/// <param name="place">Finds the project or folder that they are in, as it is now.</param>
internal sealed class ProjectItemsAutomation(IAutomation automation, ProjectAutomation owner, ProjectObject project, Func<ProjectNode?> place) : AutomationList<ProjectItem>(automation)
{
    public Project ContainingProject => owner.Interface;

    public object Parent => place() is { Kind: not ItemKind.Root } node ? owner.ItemOf(node) : owner.Interface;

    public string Kind => EnvDTE.Constants.vsProjectItemKindPhysicalFolder;

    /// <inheritdoc/>
    protected override IReadOnlyList<ProjectItem> Items => [.. (place()?.Children ?? []).Select(owner.ItemOf)];

    private string Folder => place() is { Kind: ItemKind.Folder } folder ? folder.Path : project.Project.Folder;

    public ProjectItem? AddFromFile(string FileName)
    {
        project.Add(Folder, [FileName]);

        return Automation.ItemAt(Path.GetFullPath(FileName));
    }

    public ProjectItem? AddFromFileCopy(string FilePath)
    {
        var copy = Path.Combine(Folder, Path.GetFileName(FilePath));
        File.Copy(FilePath, copy, overwrite: false);

        return AddFromFile(copy);
    }

    public ProjectItem? AddFromTemplate(string FileName, string Name)
    {
        if (Automation.Templates.At(FileName) is { } template)
        {
            var made = UiWait.For(() => Automation.Templates.MakeItemAsync(template, project.Project.Path, Folder, Name));

            return made is [var first, ..] ? Automation.ItemAt(first) : null;
        }

        var copy = Path.Combine(Folder, Name);
        File.Copy(FileName, copy, overwrite: false);

        return AddFromFile(copy);
    }

    public ProjectItem? AddFromDirectory(string Directory)
    {
        project.Add(Directory, [.. System.IO.Directory.EnumerateFiles(Directory, "*", SearchOption.AllDirectories)]);

        return Automation.ItemAt(Directory);
    }

    public ProjectItem? AddFolder(string Name, string Kind = EnvDTE.Constants.vsProjectItemKindPhysicalFolder)
    {
        var folder = Path.Combine(Folder, Name);
        Directory.CreateDirectory(folder);

        // A folder becomes part of the project with its first file.
        return Automation.ItemAt(folder) ?? owner.ItemOf(new ProjectNode(0, folder, Name, ItemKind.Folder, ""));
    }

    /// <inheritdoc/>
    protected override bool IsNamed(ProjectItem item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
