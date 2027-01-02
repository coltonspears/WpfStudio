using System.Xml.Linq;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

/// <summary>
/// Item edits for files added, renamed, moved and removed in Solution Explorer. A legacy project lists every file, so each
/// of those needs an edit; an SDK-style project finds its files itself and only needs one where it names a file outright,
/// as in <c>Compile Remove</c> or an explicit <c>Include</c>. New lines are indented like their neighbours.
/// </summary>
public sealed partial class ProjectFileEditor
{
    private static readonly string[] PathAttributes = ["Include", "Update", "Remove", "Exclude"];
    private readonly List<string> _notes = [];

    /// <summary>What an edit could not settle and the user should look at, such as an item that names a file through a property.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>The item a legacy project lists a file as, the way Visual Studio chooses it from the extension.</summary>
    public static string ItemTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "Compile",
        ".xaml" => Path.GetFileNameWithoutExtension(path).Equals("App", StringComparison.OrdinalIgnoreCase) ? "ApplicationDefinition" : "Page",
        ".resx" => "EmbeddedResource",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico" or ".ttf" or ".otf" => "Resource",
        _ => "None"
    };

    /// <summary>
    /// Lists new files. With <paramref name="everyFile"/> (a legacy project) each one is listed, code-behind under its XAML;
    /// otherwise only C# and XAML files whose default globs the project turned off. Null when nothing needs listing.
    /// </summary>
    public FileChange? AddItems(IEnumerable<string> newFiles, bool everyFile, ScaffoldProjectContext? context = null)
    {
        var files = newFiles.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var listed = new List<string>();
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            var type = everyFile ? ItemTypeFor(file)
                : extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) && context?.DefaultCompileItems == false ? "Compile"
                : extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase) && context?.DefaultPageItems == false ? "Page" : null;
            if (type is null || Items().Any(item => Names(item, file))) continue;
            var group = Items().LastOrDefault(item => item.Name.LocalName == type && item.Parent!.Attribute("Condition") is null)?.Parent ?? NewItemGroup();
            var indent = ChildIndent(group);
            var item = new XElement(Root.Name.Namespace + type, new XAttribute("Include", Relative(file)));
            if (everyFile) AddLegacyMetadata(item, type, file, files, indent + Unit(group));
            if (item.HasElements) item.Add(new XText(indent));
            Append(group, item, indent);
            listed.Add(file);
        }
        return listed.Count == 0 ? null : Change(listed.Count == 1 ? $"List {Path.GetFileName(listed[0])} in the project" : $"List {listed.Count} files in the project");
    }

    /// <summary>
    /// Points every item that names <paramref name="oldPath"/>, a file or a folder, at <paramref name="newPath"/>, and a
    /// <c>DependentUpon</c> that names a renamed file at its new name. Null when the project names none of it.
    /// </summary>
    public FileChange? RenameItems(string oldPath, string newPath)
    {
        oldPath = Path.GetFullPath(oldPath); newPath = Path.GetFullPath(newPath);
        var changed = false;
        foreach (var item in Items().ToArray())
        {
            foreach (var attribute in item.Attributes().Where(attribute => PathAttributes.Contains(attribute.Name.LocalName)).ToArray())
            {
                var parts = Parts(attribute.Value).ToArray();
                var renamed = parts.Select(part => IsPath(item, part) ? Moved(part, oldPath, newPath) ?? part : part).ToArray();
                if (!parts.SequenceEqual(renamed)) { attribute.Value = string.Join(';', renamed); changed = true; }
                else if (parts.Any(part => IsPattern(part) && part.Contains("$(", StringComparison.Ordinal) && part.Contains(Path.GetFileName(oldPath), StringComparison.OrdinalIgnoreCase)))
                    _notes.Add($"{item.Name.LocalName} {attribute.Name.LocalName}=\"{attribute.Value}\" in {Path.GetFileName(_projectPath)} may still name {Path.GetFileName(oldPath)}. Check it.");
            }
            // DependentUpon is a file name beside the item, so only a rename in place changes it.
            var oldName = Path.GetFileName(oldPath); var newName = Path.GetFileName(newPath);
            if (oldName.Equals(newName, StringComparison.OrdinalIgnoreCase) || !SameDirectory(oldPath, newPath)) continue;
            bool BesideRenamed() => item.Attribute("Include") is { } include && Parts(include.Value).Select(Resolve).OfType<string>().Any(path => SameDirectory(path, newPath));
            if (item.Elements().FirstOrDefault(element => element.Name.LocalName == "DependentUpon") is { } dependent && dependent.Value.Trim().Equals(oldName, StringComparison.OrdinalIgnoreCase) && BesideRenamed())
            { dependent.Value = newName; changed = true; }
            if (item.Attribute("DependentUpon") is { } inline && inline.Value.Trim().Equals(oldName, StringComparison.OrdinalIgnoreCase) && BesideRenamed())
            { inline.Value = newName; changed = true; }
        }
        return changed ? Change($"Rename {Path.GetFileName(oldPath)} to {Path.GetFileName(newPath)} in the project") : null;
    }

    /// <summary>Removes every item that names one of <paramref name="paths"/>, files or folders, and an item group left empty. Null when the project names none of them.</summary>
    public FileChange? RemoveItems(IEnumerable<string> paths)
    {
        var removed = paths.Select(Path.GetFullPath).ToArray();
        return TakeOut(removed, PathAttributes) ? Change(removed.Length == 1 ? $"Remove {Path.GetFileName(removed[0])} from the project" : $"Remove {removed.Length} items from the project") : null;
    }

    /// <summary>Takes the paths, and everything under them, out of the items' given attributes. True when any named one.</summary>
    /// <param name="references">False leaves references to other projects, which are not part of the folder they are in.</param>
    /// <param name="stays">What an item goes on naming all the same.</param>
    private bool TakeOut(IReadOnlyCollection<string> paths, IReadOnlyCollection<string> attributes, bool references = true, Func<XElement, string, bool>? stays = null)
    {
        var changed = false;
        foreach (var item in Items().ToArray())
        {
            if (!references && item.Name.LocalName == "ProjectReference") continue;
            foreach (var attribute in item.Attributes().Where(attribute => attributes.Contains(attribute.Name.LocalName)).ToArray())
            {
                var parts = Parts(attribute.Value).ToArray();
                var kept = parts.Where(part => !IsPath(item, part) || stays?.Invoke(item, part) == true || !paths.Any(path => Names(part, path) || IsUnder(part, path) || StaysIn(part, path))).ToArray();
                if (kept.Length == parts.Length) continue;
                changed = true;
                if (kept.Length > 0)
                {
                    attribute.Value = string.Join(';', kept);
                    continue;
                }
                // An item that leaves nothing out any more still takes in what it did.
                if (attribute.Name.LocalName == "Exclude")
                {
                    attribute.Remove();
                    continue;
                }
                var group = item.Parent!;
                RemoveWithIndent(item);
                if (!group.HasElements) RemoveWithIndent(group);
                break;
            }
        }
        return changed;
    }

    /// <summary>The projects this file references by a literal path, as full paths.</summary>
    public IReadOnlyList<string> ProjectReferences() => Items().Where(item => item.Name.LocalName == "ProjectReference" && item.Attribute("Include") is not null)
        .SelectMany(item => Parts(item.Attribute("Include")!.Value)).Select(Resolve).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// References another project the way Visual Studio writes it in a legacy project: its relative path, its name and,
    /// when the referenced project declares one, its project GUID. Null when it is referenced already.
    /// </summary>
    public FileChange? AddProjectReference(string referencedProjectPath, string? referencedProjectGuid = null)
    {
        referencedProjectPath = Path.GetFullPath(referencedProjectPath);
        if (ProjectReferences().Contains(referencedProjectPath, StringComparer.OrdinalIgnoreCase)) return null;
        var group = Items().LastOrDefault(item => item.Name.LocalName == "ProjectReference" && item.Parent!.Attribute("Condition") is null)?.Parent ?? NewItemGroup();
        var indent = ChildIndent(group); var inner = indent + Unit(group);
        var ns = Root.Name.Namespace;
        var reference = new XElement(ns + "ProjectReference", new XAttribute("Include", Relative(referencedProjectPath)));
        if (!string.IsNullOrWhiteSpace(referencedProjectGuid)) reference.Add(new XText(inner), new XElement(ns + "Project", referencedProjectGuid.Trim()));
        reference.Add(new XText(inner), new XElement(ns + "Name", Path.GetFileNameWithoutExtension(referencedProjectPath)), new XText(indent));
        Append(group, reference, indent);
        return Change($"Reference {Path.GetFileNameWithoutExtension(referencedProjectPath)}");
    }

    /// <summary>The ProjectGuid a legacy project file declares, braces included; null for an SDK-style project, which has none.</summary>
    public string? DeclaredProjectGuid => _project.Descendants().FirstOrDefault(element => element.Name.LocalName == "ProjectGuid")?.Value.Trim() is { Length: > 0 } guid ? guid : null;

    private XElement Root => _project.Root!;

    /// <summary>Every item of every item group, including those under a Choose.</summary>
    private IEnumerable<XElement> Items() => _project.Descendants().Where(element => element.Parent?.Name.LocalName == "ItemGroup");

    private static IEnumerable<string> Parts(string value) => value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>A wildcard, property, item or metadata reference: something only MSBuild can turn into paths.</summary>
    private static bool IsPattern(string part) => part.IndexOfAny(['*', '?']) >= 0 || part.Contains("$(", StringComparison.Ordinal) || part.Contains("@(", StringComparison.Ordinal) || part.Contains("%(", StringComparison.Ordinal);

    /// <summary>Items that name a package, a namespace or the like, which can be spelled as a folder is.</summary>
    private static readonly HashSet<string> NamedItems = new(StringComparer.Ordinal)
    {
        "PackageReference", "PackageVersion", "GlobalPackageReference", "PackageDownload", "FrameworkReference", "COMReference", "Using", "InternalsVisibleTo",
        "AssemblyAttribute", "AssemblyMetadata", "ProjectCapability", "SupportedPlatform", "TrimmerRootAssembly", "BootstrapperPackage", "Service"
    };

    private static bool IsPath(XElement item, string part) => item.Name.LocalName switch
    {
        // An assembly's name, unless it is written as a file.
        "Reference" => part.AsSpan().ContainsAny('\\', '/'),
        var type => !NamedItems.Contains(type)
    };

    /// <summary>
    /// A pattern with wildcards cut in two: the folder it searches, in full, and what it looks for there. Null for a literal path
    /// and for a pattern made of properties.
    /// </summary>
    private (string Folder, string Wanted)? Pattern(string part)
    {
        if (part.AsSpan().ContainsAny("$@%") || part.AsSpan().IndexOfAny('*', '?') < 0) return null;
        var segments = part.Replace('/', '\\').Split('\\');
        var literal = segments.TakeWhile(segment => segment.AsSpan().IndexOfAny('*', '?') < 0).ToArray();
        return Resolve(literal.Length == 0 ? "." : string.Join('\\', literal) + "\\") is { } folder
            ? (Path.TrimEndingDirectorySeparator(folder), string.Join('\\', segments[literal.Length..])) : null;
    }

    /// <summary>Whether a pattern looks for files in a folder only, as <c>Views\**</c> does in Views.</summary>
    private bool StaysIn(string part, string folder) => Pattern(part) is { } pattern
        && (pattern.Folder.Equals(Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase) || IsUnder(pattern.Folder, folder));

    /// <summary>The full path a literal item names, or null for a pattern and for text that is no path.</summary>
    private string? Resolve(string part)
    {
        if (IsPattern(part)) return null;
        try { return Path.GetFullPath(part.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar), _rootDirectory); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private bool Names(string part, string path) => Resolve(part) is { } full && full.Equals(path, StringComparison.OrdinalIgnoreCase);
    private bool Names(XElement item, string path) => item.Attribute("Include") is { } include && Parts(include.Value).Any(part => Names(part, path));
    private bool IsUnder(string part, string folder) => Resolve(part) is { } full && full.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static bool SameDirectory(string first, string second) => string.Equals(Path.GetDirectoryName(first), Path.GetDirectoryName(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>The part rewritten for a file or folder that moved; null when the part names neither it nor anything in it.</summary>
    private string? Moved(string part, string oldPath, string newPath)
    {
        if (Names(part, oldPath)) return Relative(newPath);
        if (StaysIn(part, oldPath))
        {
            var (folder, rest) = Pattern(part)!.Value;
            return Relative(Path.Combine(newPath, Path.GetRelativePath(oldPath, folder), rest));
        }
        return IsUnder(part, oldPath) ? Relative(Path.Combine(newPath, Path.GetRelativePath(oldPath, Resolve(part)!))) : null;
    }

    /// <summary>Project files write paths with backslashes, which MSBuild reads on every system.</summary>
    private string Relative(string path) => Path.GetRelativePath(_rootDirectory, path).Replace('/', '\\');

    private void AddLegacyMetadata(XElement item, string type, string file, IReadOnlyCollection<string> added, string indent)
    {
        var ns = Root.Name.Namespace;
        if (type is "Page" or "ApplicationDefinition")
        {
            item.Add(new XText(indent), new XElement(ns + "SubType", "Designer"), new XText(indent), new XElement(ns + "Generator", "MSBuild:Compile"));
            return;
        }
        // MainWindow.xaml.cs belongs under MainWindow.xaml, which is how Visual Studio nests it in a legacy project.
        var owner = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        if (type == "Compile" && Path.GetExtension(owner).Equals(".xaml", StringComparison.OrdinalIgnoreCase)
            && (added.Contains(owner, StringComparer.OrdinalIgnoreCase) || File.Exists(owner) || Items().Any(existing => Names(existing, owner))))
            item.Add(new XText(indent), new XElement(ns + "DependentUpon", Path.GetFileName(owner)), new XText(indent), new XElement(ns + "SubType", "Code"));
    }

    private XElement NewItemGroup()
    {
        var group = new XElement(Root.Name.Namespace + "ItemGroup");
        if (Root.Elements().LastOrDefault(element => element.Name.LocalName == "ItemGroup") is { } last)
        {
            var indent = IndentOf(last);
            last.AddAfterSelf(new XText(indent), group);
            group.Add(new XText(indent));
        }
        else
        {
            var indent = ChildIndent(Root);
            Append(Root, group, indent);
            group.Add(new XText(indent));
        }
        return group;
    }

    /// <summary>Adds a child on a line of its own after the parent's last element, keeping the parent's closing tag on its line.</summary>
    internal static void Append(XElement parent, XElement child, string indent)
    {
        if (parent.Elements().LastOrDefault() is { } last) { last.AddAfterSelf(new XText(indent), child); return; }
        var closing = parent.LastNode is XText text && string.IsNullOrWhiteSpace(text.Value) ? text : null;
        if (closing is not null) closing.AddBeforeSelf(new XText(indent), child);
        else parent.Add(new XText(indent), child, new XText(IndentOf(parent)));
    }

    /// <summary>The line break and indentation written before an element; empty when it shares its line with what precedes it.</summary>
    internal static string IndentOf(XElement element) =>
        element.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value) && text.Value.LastIndexOf('\n') is >= 0 and var line ? text.Value[line..] : "";

    /// <summary>The indentation of a parent's children: that of the ones it has, else one step in from its own.</summary>
    internal static string ChildIndent(XElement parent) =>
        parent.Elements().LastOrDefault() is { } last ? IndentOf(last) : IndentOf(parent) is { Length: > 0 } own ? own + Unit(parent) : "";

    /// <summary>One step of indentation as the file writes it, measured between an element and its parent; two spaces when the file gives no example.</summary>
    internal static string Unit(XElement element)
    {
        for (var current = element; current.Parent is { } parent; current = parent)
        {
            string inner = IndentOf(current), outer = IndentOf(parent);
            if (inner.Length > outer.Length && outer.Length > 0) return inner[outer.Length..];
            if (parent.Parent is null && inner.Length > 1) return inner[1..];
        }
        return "  ";
    }

    private static void RemoveWithIndent(XElement element)
    {
        if (element.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value)) text.Remove();
        element.Remove();
    }
}
