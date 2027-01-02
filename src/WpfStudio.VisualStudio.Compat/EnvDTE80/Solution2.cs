using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The open solution.
/// </summary>
public interface Solution2 : _Solution
{
    Project AddSolutionFolder(string Name);

    string GetProjectTemplate(string TemplateName, string Language);

    string GetProjectItemTemplate(string TemplateName, string Language);
}
