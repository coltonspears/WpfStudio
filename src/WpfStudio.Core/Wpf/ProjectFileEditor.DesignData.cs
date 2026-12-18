using System.Xml.Linq;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

public sealed partial class ProjectFileEditor
{
    /// <summary>The build action of design data the designer constructs with constructors and setters.</summary>
    public const string CreatableDesignData = "DesignDataWithDesignTimeCreatableTypes";
    /// <summary>The build action of design data read without constructors.</summary>
    public const string DesignData = "DesignData";

    /// <summary>
    /// Lists a design data file with its build action, so the build does not compile it as a page: in an SDK-style project
    /// every .xaml file is a Page unless removed. An item already naming the file is replaced, a <c>Page Remove</c> already
    /// there is kept. Null when the project already lists the file this way.
    /// </summary>
    public FileChange? ListDesignData(string path, bool creatable)
    {
        string file = Path.GetFullPath(path);
        string type = creatable ? CreatableDesignData : DesignData;
        var items = Items().ToArray();
        bool listed = items.Any(item => item.Name.LocalName == type && item.Attribute("Include") is { } include && Parts(include.Value).Count() == 1 && Names(include.Value, file));
        bool pageRemoved = items.Any(item => item.Name.LocalName == "Page" && item.Attribute("Remove") is { } remove && Parts(remove.Value).Any(part => Names(part, file)));
        bool otherwiseIncluded = items.Any(item => item.Name.LocalName != type && item.Attribute("Include") is { } include && Parts(include.Value).Any(part => Names(part, file)));
        if (listed && pageRemoved && !otherwiseIncluded) return null;
        foreach (var item in items.Where(item => item.Attribute("Include") is { } include && Parts(include.Value).Any(part => Names(part, file))).ToArray())
        {
            // An item that lists several files keeps the others.
            var include = item.Attribute("Include")!;
            var rest = Parts(include.Value).Where(part => !Names(part, file)).ToArray();
            if (rest.Length > 0) include.Value = string.Join(';', rest);
            else RemoveWithIndent(item);
        }
        var group = NewItemGroup();
        string indent = ChildIndent(group);
        if (!pageRemoved) Append(group, new XElement(Root.Name.Namespace + "Page", new XAttribute("Remove", Relative(file))), indent);
        Append(group, new XElement(Root.Name.Namespace + type, new XAttribute("Include", Relative(file))), indent);
        return Change($"List {Path.GetFileName(file)} as design data");
    }
}
