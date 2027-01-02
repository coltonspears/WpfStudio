using System.Xml.Linq;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Projects;

/// <summary>
/// Reads and edits which files of a project have a custom tool.
/// </summary>
public sealed class CustomToolItems
{
    private const string Generator = "Generator";
    private const string LastGenOutput = "LastGenOutput";

    private readonly string _projectPath;
    private readonly string _projectText;
    private readonly string _folder;
    private readonly XDocument _project;

    /// <summary>
    /// Reads a project.
    /// </summary>
    /// <param name="projectPath">The project file.</param>
    /// <param name="projectText">Its text.</param>
    public CustomToolItems(string projectPath, string projectText)
    {
        _projectPath = projectPath;
        _projectText = projectText;
        _folder = Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? "";
        _project = XDocument.Parse(projectText, LoadOptions.PreserveWhitespace);
    }

    /// <summary>
    /// The custom tool of a file, or null when it has none.
    /// </summary>
    /// <param name="file">The file.</param>
    public CustomToolItem? Find(string file)
    {
        var items = ItemsOf(file).ToList();

        // Of several items for the same file, the last one counts, as in a build.
        return Last(items, Generator) is { } tool ? new CustomToolItem(tool, Last(items, "CustomToolNamespace"), Last(items, LastGenOutput)) : null;
    }

    /// <summary>
    /// Gives a file a custom tool or takes it away.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="kind">What the build does with the file, such as None.</param>
    /// <param name="tool">The tool, or null for none.</param>
    /// <returns>The edit, or null when nothing changes.</returns>
    public FileChange? SetTool(string file, string kind, string? tool)
    {
        if (Find(file)?.Tool == tool)
        {
            return null;
        }

        if (tool is null)
        {
            foreach (var item in ItemsOf(file).ToList())
            {
                Remove(item, Generator);
                Remove(item, LastGenOutput);
                RemoveIfEmpty(item);
            }

            return Change($"Take the custom tool away from {Path.GetFileName(file)}");
        }

        Set(ItemFor(file, kind), Generator, tool);

        return Change($"Set the custom tool of {Path.GetFileName(file)} to {tool}");
    }

    /// <summary>
    /// Notes which file a custom tool has made, and puts that file below its source in the Solution Explorer.
    /// </summary>
    /// <param name="file">The source.</param>
    /// <param name="output">The file that was made.</param>
    /// <param name="outputKind">What the build does with the file that was made.</param>
    /// <returns>The edit, or null when the project says so already.</returns>
    public FileChange? SetOutput(string file, string output, string outputKind)
    {
        var name = Path.GetFileName(output);
        if (Find(file) is not { } tool || tool.LastOutput == name)
        {
            return null;
        }

        Set(ItemsOf(file).Last(item => ValueOf(item, Generator) is not null), LastGenOutput, name);
        var made = ItemFor(output, outputKind);
        if (outputKind == "Compile")
        {
            Set(made, "DesignTime", "True");
            Set(made, "AutoGen", "True");
        }

        Set(made, "DependentUpon", Path.GetFileName(file));

        return Change($"Note that {name} is made from {Path.GetFileName(file)}");
    }

    private static string? Last(IEnumerable<XElement> items, string name) => items.Select(item => ValueOf(item, name)).LastOrDefault(value => value is not null);

    private static string? ValueOf(XElement item, string name)
    {
        var value = item.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value ?? item.Attribute(name)?.Value;

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static void Set(XElement item, string name, string value)
    {
        if (item.Attribute(name) is { } attribute)
        {
            attribute.Value = value;
        }
        else if (item.Elements().FirstOrDefault(child => child.Name.LocalName == name) is { } child)
        {
            child.Value = value;
        }
        else
        {
            var indent = item.HasElements ? ProjectFileEditor.ChildIndent(item) : ProjectFileEditor.IndentOf(item) + ProjectFileEditor.Unit(item);
            ProjectFileEditor.Append(item, new XElement(item.Name.Namespace + name, value), indent);
        }
    }

    private static void Remove(XElement item, string name)
    {
        item.Attribute(name)?.Remove();
        List<XElement> children = [.. item.Elements().Where(child => child.Name.LocalName == name)];
        foreach (var child in children)
        {
            RemoveWithIndent(child);
        }
    }

    // What only said that the file has a tool says nothing any more.
    private static void RemoveIfEmpty(XElement item)
    {
        if (item.HasElements || item.Attribute("Update") is null || item.Attributes().Count() > 1)
        {
            return;
        }

        var group = item.Parent;
        RemoveWithIndent(item);
        if (group is { HasElements: false })
        {
            RemoveWithIndent(group);
        }
    }

    private static void RemoveWithIndent(XElement element)
    {
        if (element.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value))
        {
            text.Remove();
        }

        element.Remove();
    }

    private FileChange Change(string description) => new(_projectPath, _projectText, ProjectFileEditor.Serialize(_project, _projectText), description);

    private IEnumerable<XElement> ItemsOf(string file) =>
        _project.Descendants().Where(element => element.Parent?.Name.LocalName == "ItemGroup" && Names(element, file));

    private bool Names(XElement item, string file)
    {
        var identity = item.Attribute("Include")?.Value ?? item.Attribute("Update")?.Value;
        if (identity is null || identity.AsSpan().ContainsAny("*?;$@%"))
        {
            return false;
        }

        try
        {
            return Path.GetFullPath(identity.Replace('/', '\\'), _folder).Equals(Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            // Some other kind of item, whose name is no path.
            return false;
        }
    }

    private XElement ItemFor(string file, string kind)
    {
        if (ItemsOf(file).LastOrDefault() is { } existing)
        {
            return existing;
        }

        var root = _project.Root ?? throw new InvalidOperationException("The project file is empty.");
        var group = new XElement(root.Name.Namespace + "ItemGroup");
        ProjectFileEditor.Append(root, group, ProjectFileEditor.ChildIndent(root));
        var item = new XElement(root.Name.Namespace + kind, new XAttribute("Update", Path.GetRelativePath(_folder, file)));
        ProjectFileEditor.Append(group, item, ProjectFileEditor.IndentOf(group) + ProjectFileEditor.Unit(group));

        return item;
    }
}
