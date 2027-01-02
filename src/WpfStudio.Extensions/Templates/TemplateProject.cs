namespace WpfStudio.Extensions.Templates;

/// <summary>
/// A project that a template for several makes.
/// </summary>
/// <param name="Name">The project's name, which may hold parameters, or empty for the name of its template.</param>
/// <param name="File">The project's own template, from the folder of the template for several.</param>
/// <param name="IsSharing">Whether the project also gets the parameters of the template for several, each as <c>$ext_name$</c>.</param>
public sealed record TemplateProject(string Name, string File, bool IsSharing);
