using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

/// <summary>Files that stay on disk and are not part of the project, the way Visual Studio writes it, and taking them in again.</summary>
public sealed partial class ProjectFileEditor
{
    private static readonly string[] TypesInFolder = ["Compile", "EmbeddedResource", "None", "Page"];
    private static readonly string[] BuildActions = ["AdditionalFiles", "ApplicationDefinition", "Compile", "Content", "EmbeddedResource", "None", "Page", "Resource", "SplashScreen"];

    /// <summary>
    /// Takes files and folders out of the project. A legacy project no longer lists them. One that finds its files itself gets a
    /// <c>Remove</c> for each, and keeps listing those with a build action the SDK would not give them, for when they are included again.
    /// Null when the project holds none of them.
    /// </summary>
    public FileChange? ExcludeItems(IEnumerable<string> files, IEnumerable<string> folders, bool everyFile, ScaffoldProjectContext? context = null)
    {
        var fileList = files.Select(Path.GetFullPath).ToArray();
        var folderList = folders.Select(Path.GetFullPath).ToArray();
        var changed = TakeOut([.. fileList, .. folderList], ["Include", "Update"], references: false, stays: everyFile ? null : HasOwnAction);
        // What a pattern of the project's own still takes in is taken out after it.
        foreach (var item in Items().Where(item => item.Attribute("Include") is not null).ToArray())
        {
            foreach (var file in fileList.Where(file => TakesIn(item, file))) changed |= LeaveAfter(item, Relative(file));
            foreach (var folder in folderList.Where(folder => ReachesInto(item, folder))) changed |= LeaveAfter(item, Everything(folder));
            if (everyFile) continue;
            foreach (var part in Parts(item.Attribute("Include")!.Value).Where(part => HasOwnAction(item, part)))
                if (fileList.Any(file => Names(part, file)) || folderList.Any(folder => IsUnder(part, folder))) changed |= LeaveAfter(item, Relative(Resolve(part)!));
        }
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

        bool LeaveAfter(XElement item, string path)
        {
            var type = item.Name.LocalName;
            if (Items().SkipWhile(other => other != item).Any(other => other.Name.LocalName == type && other.Attribute("Remove") is { } remove && Parts(remove.Value).Contains(path, StringComparer.OrdinalIgnoreCase))) return false;
            item.AddAfterSelf(new XText(IndentOf(item)), new XElement(Root.Name.Namespace + type, new XAttribute("Remove", path)));
            return true;
        }
    }

    /// <summary>Whether an item gives the file it names a build action that the SDK would not.</summary>
    private bool HasOwnAction(XElement item, string part) => BuildActions.Contains(item.Name.LocalName) && Resolve(part) is { } file && DefaultType(file) != item.Name.LocalName;

    /// <summary>Whether an item's pattern takes in a file.</summary>
    private bool TakesIn(XElement item, string file) => item.Attribute("Include") is { } include && Parts(include.Value).Any(part => IsPath(item, part) && Covers(part, file))
        && !(item.Attribute("Exclude") is { } exclude && Parts(exclude.Value).Any(part => Names(part, file) || Covers(part, file)));

    /// <summary>Whether an item's pattern looks for files in a folder among others.</summary>
    private bool ReachesInto(XElement item, string folder) => Parts(item.Attribute("Include")!.Value)
        .Any(part => IsPath(item, part) && Pattern(part) is { } pattern && IsUnder(folder, pattern.Folder) && pattern.Wanted.AsSpan().IndexOf('\\') >= 0);

    /// <summary>
    /// Takes files and folders into the project again: what left them out goes, and a file that is still not found is listed.
    /// Null when the project file has nothing to do with it, as when a property or an imported file leaves them out.
    /// </summary>
    /// <param name="files">The files, those in the folders among them.</param>
    public FileChange? IncludeItems(IEnumerable<string> files, IEnumerable<string> folders, bool everyFile, ScaffoldProjectContext? context = null)
    {
        var fileList = files.Select(Path.GetFullPath).ToArray();
        var folderList = folders.Select(Path.GetFullPath).ToArray();
        var changed = TakeOut([.. fileList, .. folderList], ["Remove", "Exclude"], references: false);
        foreach (var file in fileList)
        {
            var listed = everyFile ? null : Items().FirstOrDefault(item => item.Attribute("Include") is { } include && Parts(include.Value).Any(part => Names(part, file) && HasOwnAction(item, part)));
            var type = listed?.Name.LocalName ?? (everyFile ? ItemTypeFor(file) : DefaultType(file));
            var later = listed is null ? Items() : Items().SkipWhile(item => item != listed);
            if (!later.Any(item => item.Name.LocalName == type && item.Attribute("Remove") is { } remove && Parts(remove.Value).Any(part => Covers(part, file))))
            {
                if (listed is not null) continue;
                var isFound = !everyFile && IsFoundByDefault(type, context) || Items().Any(item => TakesIn(item, file));
                changed |= !isFound && AddItems([file], everyFile, context) is not null;
                continue;
            }
            // After the pattern that leaves it out, which stays for the others.
            var group = NewItemGroup();
            Append(group, new XElement(Root.Name.Namespace + type, new XAttribute("Include", Relative(file))), ChildIndent(group));
            changed = true;
        }
        var chosen = folderList.Concat(fileList.Where(file => !folderList.Any(folder => IsUnder(file, folder)))).ToArray();
        return changed ? Change($"Include {Named(chosen)} in the project") : null;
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
