using System.IO;
using WpfStudio.Core.Projects;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// The templates of extensions in the forms for new items and new projects.
/// </summary>
public sealed class OfferedTemplateChoices
{
    private const string Language = "CSharp";

    /// <summary>
    /// The templates that extensions bring, or null while no extensions run.
    /// </summary>
    public IExtensionTemplates? Source { get; set; }

    /// <summary>
    /// What a new item can be: WpfStudio's own kinds, then those of extensions.
    /// </summary>
    public IReadOnlyList<ExplorerItemKind> ItemKinds =>
    [
        .. ExplorerItemKind.All,
        .. TemplatesOf(TemplateKind.Item).Select(template => new ExplorerItemKind(template.Name, DescriptionOf(template), "File") { Template = template })
    ];

    /// <summary>
    /// The name that a form begins with: "Widget.cs" becomes "Widget1.cs", and the next number when there is one already.
    /// </summary>
    /// <param name="template">The chosen template.</param>
    /// <param name="directory">Where the file goes.</param>
    public static string SuggestedName(ExtensionTemplate template, string directory)
    {
        var name = Path.GetFileNameWithoutExtension(template.DefaultName);
        if (name.Length == 0)
        {
            return "";
        }

        var ending = Path.GetExtension(template.DefaultName);

        return Enumerable
            .Range(1, int.MaxValue)
            .Select(number => $"{name}{number}{ending}")
            .First(candidate => !File.Exists(Path.Combine(directory, candidate)));
    }

    /// <summary>
    /// The templates for a new project, those of extensions last.
    /// </summary>
    /// <param name="templates">The templates of the .NET SDK.</param>
    public IReadOnlyList<ProjectTemplate> ProjectsWith(IReadOnlyList<ProjectTemplate> templates) =>
    [
        .. templates,
        .. TemplatesOf(TemplateKind.Project, TemplateKind.ProjectGroup).Select(template => new ExtensionProjectTemplate(template))
    ];

    /// <summary>
    /// Makes an item.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="project">The path of the project it goes into.</param>
    /// <param name="directory">Where its files go.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The files that were made. None when a wizard was cancelled.</returns>
    public async Task<IReadOnlyList<string>> MakeItemAsync(ExtensionTemplate template, string project, string directory, string name) =>
        Source is null ? [] : await Source.MakeItemAsync(template, project, directory, name);

    /// <summary>
    /// Makes a project, or several.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="folder">The new folder that they go into.</param>
    /// <param name="name">The name.</param>
    /// <returns>The project files that were made. None when a wizard was cancelled.</returns>
    public async Task<IReadOnlyList<string>> MakeProjectAsync(ExtensionTemplate template, string folder, string name) =>
        Source is null ? [] : await Source.MakeProjectAsync(template, folder, name);

    private static string DescriptionOf(ExtensionTemplate template) => template.Description.Length > 0 ? template.Description : template.Source;

    private IEnumerable<ExtensionTemplate> TemplatesOf(params TemplateKind[] kinds) =>
        Source?.For(Language).Where(template => kinds.Contains(template.Kind)) ?? [];
}
