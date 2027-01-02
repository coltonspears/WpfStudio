namespace WpfStudio.Extensions.Templates;

/// <summary>
/// The templates that extensions bring.
/// </summary>
public interface IExtensionTemplates
{
    /// <summary>
    /// The templates for a kind of project that people can choose, in their order.
    /// </summary>
    /// <param name="language">The kind of project, such as <c>CSharp</c>.</param>
    IReadOnlyList<ExtensionTemplate> For(string language);

    /// <summary>
    /// The template in a file, or null when no extension has it.
    /// </summary>
    /// <param name="file">The <c>.vstemplate</c> file.</param>
    ExtensionTemplate? At(string file);

    /// <summary>
    /// Makes files in a project and opens those that the template says.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="project">The project file.</param>
    /// <param name="folder">The folder that the files go to.</param>
    /// <param name="name">The name that the user typed.</param>
    /// <returns>The files, or none when the user or the template's wizard has called it off.</returns>
    Task<IReadOnlyList<string>> MakeItemAsync(ExtensionTemplate template, string project, string folder, string name);

    /// <summary>
    /// Makes a project, or several, and adds them to the solution.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="folder">The folder for the project, which is made.</param>
    /// <param name="name">The name that the user typed.</param>
    /// <returns>The project files, or none when the template's wizard has called it off.</returns>
    Task<IReadOnlyList<string>> MakeProjectAsync(ExtensionTemplate template, string folder, string name);
}
