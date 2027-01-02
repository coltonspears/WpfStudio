using System.IO;
using EnvDTE;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Builds;

/// <summary>
/// A configuration of a project.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="project">The project.</param>
/// <param name="name">The configuration's name.</param>
internal sealed class ConfigurationAutomation(IAutomation automation, ProjectObject project, string name) : AutomationObject(automation)
{
    private static readonly string[] PropertyNames = ["OutputPath", "PlatformTarget", "Optimize", "DefineConstants", "DebugSymbols"];

    public string ConfigurationName => name;

    public string PlatformName => "Any CPU";

    public object Owner => Automation.Of(project);

    public bool IsBuildable => true;

    public bool IsRunable => project.Project.IsExecutable;

    public bool IsDeployable => false;

    public Properties Properties => PropertiesAutomation.Create(Automation, parent: null, PropertyNames, Read);

    // Extensions put this path behind the project's folder.
    private object? Read(string property) => property.Equals("OutputPath", StringComparison.OrdinalIgnoreCase)
        ? project.Read("TargetDir") is { } folder ? Path.TrimEndingDirectorySeparator(Path.GetRelativePath(project.Project.Folder, folder)) + Path.DirectorySeparatorChar : null
        : project.Read(property);
}
