using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

/// <summary>Files that stay on disk and are not part of the project, the way Visual Studio writes it, and taking them in again.</summary>
public sealed partial class ProjectFileEditor
{
    private static readonly string[] TypesInFolder = ["Compile", "EmbeddedResource", "None", "Page"];

    /// <summary>
    /// Takes files and folders out of the project. A legacy project no longer lists them. One that finds its files itself gets a
    /// <c>Remove</c> for each. Null when the project holds none of them.
    /// </summary>
    public FileChange? ExcludeItems(IEnumerable<string> files, IEnumerable<string> folders, bool everyFile, ScaffoldProjectContext? context = null)
    {
        var fileList = files.Select(Path.GetFullPath).ToArray();
        var folderList = folders.Select(Path.GetFullPath).ToArray();
        var changed = TakeOut([.. fileList, .. folderList], ["Include", "Update"]);
        if (!everyFile)
        {
            foreach (var file in fileList) changed |= Leave(DefaultType(file), Relative(file));
            foreach (var folder in folderList)
                foreach (var type in TypesInFolder)
                    changed |= Leave(type, Everything(folder));
        }
        return changed ? Change($"Exclude {Named([.. fileList, .. folderList])} from the project") : null;

        bool Leave(string type, string path)
        {
            if (!IsFoundByDefault(type, context) || Items().Any(item => item.Name.LocalName == type && item.Attribute("Remove") is { } remove && Parts(remove.Value).Contains(path, StringComparer.OrdinalIgnoreCase))) return false;
            var group = Items().LastOrDefault(item => item.Name.LocalName == type && item.Attribute("Remove") is not null && item.Parent!.Attribute("Condition") is null)?.Parent ?? NewItemGroup();
            Append(group, new XElement(Root.Name.Namespace + type, new XAttribute("Remove", path)), ChildIndent(group));
            return true;
        }
    }

    /// <summary>
    /// Takes files and folders into the project again: what left them out goes, and a file that is still not found is listed.
    /// Null when the project file has nothing to do with it, as when a property or an imported file leaves them out.
    /// </summary>
    public FileChange? IncludeItems(IEnumerable<string> files, IEnumerable<string> folders, bool everyFile, ScaffoldProjectContext? context = null)
    {
        var fileList = files.Select(Path.GetFullPath).ToArray();
        var folderList = folders.Select(Path.GetFullPath).ToArray();
        var changed = TakeOut([.. fileList, .. folderList], ["Remove", "Exclude"]);
        foreach (var file in fileList)
        {
            var type = everyFile ? ItemTypeFor(file) : DefaultType(file);
            if (everyFile || !IsFoundByDefault(type, context))
            {
                changed |= AddItems([file], everyFile, context) is not null;
                continue;
            }
            if (!Items().Any(item => item.Name.LocalName == type && item.Attribute("Remove") is { } remove && Parts(remove.Value).Any(part => Covers(part, file)))) continue;
            // After the pattern that leaves it out, which stays for the others.
            var group = NewItemGroup();
            Append(group, new XElement(Root.Name.Namespace + type, new XAttribute("Include", Relative(file))), ChildIndent(group));
            changed = true;
        }
        return changed ? Change($"Include {Named([.. fileList, .. folderList])} in the project") : null;
    }

    private static string Named(IReadOnlyList<string> paths) => paths.Count == 1 ? Path.GetFileName(paths[0]) : $"{paths.Count} items";

    /// <summary>Everything in a folder, as project files write it.</summary>
    private string Everything(string folder) => Relative(folder) + @"\**";

    /// <summary>The item the .NET SDK takes a file in as by itself.</summary>
    private static string DefaultType(string file) => ItemTypeFor(file) is var type && type == "Resource" ? "None" : type;

    private static bool IsFoundByDefault(string type, ScaffoldProjectContext? context) => type switch
    {
        "Compile" => context?.DefaultCompileItems != false,
        "Page" or "ApplicationDefinition" => context?.DefaultPageItems != false,
        _ => true
    };

    /// <summary>Whether a pattern with wildcards takes in a file. One made of properties is not known to.</summary>
    private bool Covers(string pattern, string file)
    {
        if (pattern.AsSpan().ContainsAny("$@%") || pattern.AsSpan().IndexOfAny('*', '?') < 0) return false;
        var expression = Regex.Escape(pattern.Replace('/', '\\'))
            .Replace(@"\*\*\\", @"(.*\\)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", @"[^\\]*", StringComparison.Ordinal)
            .Replace(@"\?", @"[^\\]", StringComparison.Ordinal);
        return Regex.IsMatch(Relative(file), $"^{expression}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
