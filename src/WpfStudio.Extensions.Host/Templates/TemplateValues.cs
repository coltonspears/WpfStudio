using System.Globalization;
using System.IO;
using Microsoft.Win32;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// What stands for the parameters that every template can use.
/// </summary>
internal static class TemplateValues
{
    private static string NewestFramework => $"net{Environment.Version.Major}.0";

    /// <summary>
    /// The values for a new item.
    /// </summary>
    /// <param name="solution">The open solution.</param>
    /// <param name="project">The project that the item goes to.</param>
    /// <param name="spaces">The namespaces of the folder and of the project.</param>
    /// <param name="name">The name that the user typed.</param>
    public static Dictionary<string, string> ForItem(IdeSolution? solution, IdeProject project, ItemNamespaces spaces, string name)
    {
        var root = Path.GetFileNameWithoutExtension(name);
        var values = Common(solution, project.TargetFramework ?? NewestFramework);
        values["$itemname$"] = root;
        values["$safeitemname$"] = SafeName.Of(root);
        values["$safeitemrootname$"] = SafeName.Of(root);
        values["$rootname$"] = name;
        values["$fileinputname$"] = root;
        values["$fileinputextension$"] = Path.GetExtension(name);
        values["$rootnamespace$"] = spaces.Folder;
        values["$defaultnamespace$"] = spaces.Project;
        values["$projectname$"] = project.Name;
        values["$safeprojectname$"] = SafeName.OfNamespace(project.Name);

        return values;
    }

    /// <summary>
    /// The values for a new project.
    /// </summary>
    /// <param name="solution">The open solution.</param>
    /// <param name="folder">The project's folder.</param>
    /// <param name="name">The project's name.</param>
    public static Dictionary<string, string> ForProject(IdeSolution? solution, string folder, string name)
    {
        var values = Common(solution, NewestFramework);
        values["$projectname$"] = name;
        values["$safeprojectname$"] = SafeName.OfNamespace(name);
        values["$rootnamespace$"] = SafeName.OfNamespace(name);
        values["$destinationdirectory$"] = folder;

        return values;
    }

    private static Dictionary<string, string> Common(IdeSolution? solution, string framework)
    {
        var values = new Dictionary<string, string>
        {
            ["$clrversion$"] = Environment.Version.ToString(),
            ["$machinename$"] = Environment.MachineName,
            ["$registeredorganization$"] = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "RegisteredOrganization", "") as string ?? "",
            ["$solutiondirectory$"] = solution?.Folder ?? "",
            ["$specifiedsolutionname$"] = Path.GetFileNameWithoutExtension(solution?.Path) ?? "",
            ["$targetframeworkversion$"] = framework.Split('-')[0].Replace("net", "", StringComparison.OrdinalIgnoreCase),
            ["$time$"] = DateTime.Now.ToString(CultureInfo.CurrentCulture),
            ["$userdomain$"] = Environment.UserDomainName,
            ["$username$"] = Environment.UserName,
            ["$year$"] = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture)
        };
        for (var number = 1; number <= 10; number++)
        {
            values[$"$guid{number}$"] = Guid.NewGuid().ToString();
        }

        return values;
    }
}
