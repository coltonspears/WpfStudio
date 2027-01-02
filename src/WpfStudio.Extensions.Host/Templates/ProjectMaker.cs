using System.IO;
using WpfStudio.Extensions.Host.Automation;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Templates;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Makes projects from a template.
/// </summary>
/// <param name="automation">The automation model.</param>
/// <param name="wizards">Creates the wizards of templates.</param>
internal sealed class ProjectMaker(Lazy<IAutomation> automation, IWizards wizards)
{
    private IAutomation Automation => automation.Value;

    /// <summary>
    /// Makes the projects, adds them to the solution and opens the files that the template says.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="folder">The folder for the project or projects.</param>
    /// <param name="name">The name that the user typed.</param>
    /// <returns>The project files.</returns>
    public async Task<IReadOnlyList<string>> MakeAsync(ExtensionTemplate template, string folder, string name)
    {
        var isNew = !Directory.Exists(folder);
        List<MadeProject> projects;
        try
        {
            projects = template.Kind == TemplateKind.ProjectGroup
                ? await MakeGroupAsync(template, folder, name)
                : [await MakeOneAsync(template, folder, name, new Dictionary<string, string>())];
        }
        catch when (Delete(folder, isNew))
        {
            throw;
        }

        await Automation.Ide.Workspace.AddProjectsAsync([.. projects.Select(project => project.Path)]);
        foreach (var project in projects)
        {
            await FinishAsync(project);
        }

        return [.. projects.Select(project => project.Path)];
    }

    // It runs before the exception goes on, and never takes it.
    private static bool Delete(string folder, bool isNew)
    {
        if (isNew && Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return false;
    }

    private async Task<List<MadeProject>> MakeGroupAsync(ExtensionTemplate template, string folder, string name)
    {
        var run = wizards.Create(template);
        var values = TemplateValues.ForProject(Automation.Ide.Workspace.Solution, folder, name);
        run.Start(Automation.Dte, template, values);
        var shared = values.ToDictionary(pair => pair.Key.Insert(1, "ext_"), pair => pair.Value);
        List<MadeProject> made = [];
        foreach (var link in template.Projects)
        {
            var own = TemplateReader.Read(Path.Combine(template.Folder, link.File), template.Source);
            var title = link.Name.Length > 0 ? TemplateText.Fill(link.Name, values) : Path.GetFileNameWithoutExtension(link.File);
            made.Add(await MakeOneAsync(own, Path.Combine(folder, title), title, link.IsSharing ? shared : new Dictionary<string, string>()));
        }

        run.Finish();

        return made;
    }

    private async Task<MadeProject> MakeOneAsync(ExtensionTemplate template, string folder, string name, IReadOnlyDictionary<string, string> shared)
    {
        if (template.ProjectFile is not { } file)
        {
            throw new InvalidVsixException($"The template {template.Name} has no project file.");
        }

        var run = wizards.Create(template);
        var values = TemplateValues.ForProject(Automation.Ide.Workspace.Solution, folder, name);
        foreach (var (key, value) in shared)
        {
            values[key] = value;
        }

        run.Start(Automation.Dte, template, values);
        var writer = new TemplateWriter(folder, values);
        var named = file.Target.Length > 0 ? file : file with { Target = name + Path.GetExtension(file.Source) };
        var files = template.Files.Select(item => item.Target.Length > 0 ? item : item with { Target = item.Source }).ToList();
        var planned = writer.Plan([named, .. files], name);
        var taken = planned.Skip(1).Where(run.Takes).ToList();
        await writer.WriteAsync(template.Folder, [planned[0], .. taken]);

        return new MadeProject(planned[0].Path, taken, run);
    }

    private async Task FinishAsync(MadeProject made)
    {
        // Projects in the older format have to name each of their files.
        await Automation.Ide.Workspace.AddFilesAsync(made.Path, [.. made.Files.Select(file => file.Path)]);
        if (Automation.Projects.OwnerOf(made.Path) is { } project)
        {
            made.Wizards.Tell(Automation.Of(project));
        }

        foreach (var file in made.Files.Where(file => file.Template.IsOpened))
        {
            if (Automation.ItemAt(file.Path) is { } item)
            {
                made.Wizards.TellOpening(item);
            }

            await Automation.Ide.Documents.OpenAsync(file.Path);
        }

        made.Wizards.Finish();
    }
}
