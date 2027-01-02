using System.IO;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Automation;
using WpfStudio.Extensions.Templates;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Makes files in a project from a template.
/// </summary>
/// <param name="automation">The automation model.</param>
/// <param name="wizards">Creates the template's wizards.</param>
internal sealed class ItemMaker(Lazy<IAutomation> automation, IWizards wizards)
{
    private IAutomation Automation => automation.Value;

    /// <summary>
    /// Makes the files and opens those that the template says.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="project">The project.</param>
    /// <param name="folder">The folder that the files go to.</param>
    /// <param name="name">The name that the user typed.</param>
    /// <returns>The files, or none when the user has declined the change of the project.</returns>
    public async Task<IReadOnlyList<string>> MakeAsync(ExtensionTemplate template, IdeProject project, string folder, string name)
    {
        var run = wizards.Create(template);
        var values = TemplateValues.ForItem(Automation.Ide.Workspace.Solution, project, NamespacesOf(project, folder), name);
        run.Start(Automation.Dte, template, values);
        var writer = new TemplateWriter(folder, values);
        var files = writer.Plan(template.Files, name).Where(run.Takes).ToList();
        await writer.WriteAsync(template.Folder, files);
        var paths = files.Select(file => file.Path).ToList();
        if (!await Automation.Ide.Workspace.AddFilesAsync(project.Path, paths))
        {
            paths.ForEach(File.Delete);

            return [];
        }

        await FinishAsync(run, files, project);

        return paths;
    }

    private ItemNamespaces NamespacesOf(IdeProject project, string folder) => new(
        Automation.Ide.CustomTools.Find(project.Path, Path.Combine(folder, "_")).Namespace,
        Automation.Ide.CustomTools.Find(project.Path, Path.Combine(project.Folder, "_")).Namespace);

    private async Task FinishAsync(WizardRun run, IReadOnlyList<PlannedFile> files, IdeProject project)
    {
        foreach (var file in files)
        {
            if (file.Template.CustomTool.Length > 0)
            {
                await Automation.Ide.CustomTools.SetAsync(project.Path, file.Path, file.Template.CustomTool);
                await Automation.CustomTools.RunAsync(file.Path);
            }

            if (ItemAt(file) is { } item)
            {
                run.Tell(item);
            }
        }

        // A template that says of no file that it is opened gets its first one shown, as a new file always is.
        var opened = files.Where(file => file.Template.IsOpened).ToList();
        foreach (var file in opened.Count > 0 ? opened : files.Take(1))
        {
            if (ItemAt(file) is { } item)
            {
                run.TellOpening(item);
            }

            await Automation.Ide.Documents.OpenAsync(file.Path);
        }

        run.Finish();
    }

    private ProjectItem? ItemAt(PlannedFile file) => Automation.ItemAt(file.Path);
}
