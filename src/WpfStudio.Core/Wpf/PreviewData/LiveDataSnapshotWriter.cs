using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Core.Wpf.PreviewData;

/// <summary>
/// Writes data captured from a running application as a <c>d:DesignData</c> XAML file for the view model's type. When every
/// object can be built by XAML (public, named, with a public parameterless constructor) and every value goes through a public
/// setter, the file is plain design data that any XAML designer constructs. Otherwise the root is marked
/// <c>d:IsDesignTimeCreatable="False"</c>: the preview reads it without running constructors, putting each value in the field
/// behind its property, as Visual Studio's DesignData build action does with its own stand-in types. The same data always
/// gives the same text: members in name order, invariant values, fixed prefixes and line breaks.
/// </summary>
public static class LiveDataSnapshotWriter
{
    private const string Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string Design = "http://schemas.microsoft.com/expression/blend/2008";
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly string[] Reserved = ["x", "d", "mc", "xml", "xmlns", "sys"];

    public static LiveDataWriteResult Write(LiveDataWriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var root = request.Root;
        if (root.Kind == LiveDataKinds.Null) return Fail("The element's DataContext is null, so there is no data to capture.");
        if (root.Kind == LiveDataKinds.List) return Fail("The DataContext is a list. Select an element whose DataContext is a single object, such as the view's root.");
        if (root.Kind == LiveDataKinds.Omitted) return Fail(root.Note ?? "The DataContext could not be read.");
        if (root.Kind != LiveDataKinds.Object) return Fail("The DataContext is a single value, not an object with properties, so it cannot be a view's design data.");
        var writer = new Writer(request);
        if (!writer.CanName(root.Type, root.Assembly)) return Fail($"{root.Type} is a nested or generic type, which XAML cannot name, so it cannot be written as design data.");
        var element = writer.Object(root, "");
        var document = writer.Finish(element);
        return new(Serialize(document), writer.Creatable, writer.Notes, RootType: root.Type);
    }

    /// <summary>The comment the file starts with. It says where the data came from and how it is read, in words a reader of the file understands.</summary>
    public static string Header(bool creatable) =>
        " Design data captured from the running application by WpfStudio's Live XAML. Capture again to update it. "
        + (creatable
            ? "Each object is built with its parameterless constructor and its properties set, as XAML builds any object. "
            : "d:IsDesignTimeCreatable=\"False\": the designer reads it without running constructors, setting the field behind each property. ")
        + "Values whose names look secret were left empty. ";

    private static string Serialize(XDocument document)
    {
        var builder = new StringBuilder();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true, IndentChars = "    ", NewLineChars = "\r\n", NewLineHandling = NewLineHandling.Replace };
        using (var xml = XmlWriter.Create(builder, settings)) document.Save(xml);
        return builder.Append("\r\n").ToString();
    }

    private static LiveDataWriteResult Fail(string error) => new(null, false, [], error);

    private sealed class Writer(LiveDataWriteRequest request)
    {
        // Namespace mapping (clr-namespace URI) to prefix, in the order first used; written sorted by prefix.
        private readonly Dictionary<string, string> _prefixes = new(StringComparer.Ordinal);
        private readonly List<string> _notes = [];
        private readonly HashSet<string> _noted = new(StringComparer.Ordinal);
        private readonly XNamespace _xaml = Xaml;
        public bool Creatable { get; private set; } = true;
        public IReadOnlyList<string> Notes => _notes;

        public XElement Object(LiveDataValue value, string path)
        {
            string type = value.Type!;
            string simple = Simple(type);
            var name = ElementName(type, value.Assembly);
            var element = new XElement(name);
            if (!value.CanConstruct) NotCreatable($"{simple} has no public parameterless constructor, or is not a public type.");
            foreach (var member in (value.Members ?? []).OrderBy(member => member.Name, StringComparer.Ordinal))
            {
                string memberPath = path.Length == 0 ? member.Name : path + "." + member.Name;
                if (request.Excluded.Contains(memberPath) || member.Value.Kind == LiveDataKinds.Omitted) continue;
                if (!IsName(member.Name))
                {
                    Note($"{simple}.{member.Name} was left out: its name cannot be written in XAML.");
                    continue;
                }
                switch (member.Value.Kind)
                {
                    case LiveDataKinds.Null:
                        RequireSetter(simple, member);
                        element.SetAttributeValue(member.Name, "{x:Null}");
                        break;
                    case LiveDataKinds.Value when member.TextLosesType || member.DeclaredType is "System.Object" or "System.ValueType" or "System.Enum":
                        // The declared type would read the text back as a string, or not at all: the value names its own type.
                        if (ScalarItem(member.Value) is not { } typed)
                        {
                            Note($"{simple}.{member.Name} was left out: it is declared as {member.DeclaredType} and holds a {member.Value.Type}, which design data cannot name.");
                            break;
                        }
                        RequireSetter(simple, member);
                        element.Add(new XElement(PropertyName(name, member.Name), typed));
                        break;
                    case LiveDataKinds.Value:
                        RequireSetter(simple, member);
                        string text = member.Value.Text ?? "";
                        // An attribute that starts with a brace is a markup extension unless escaped.
                        element.SetAttributeValue(member.Name, text.StartsWith('{') ? "{}" + text : text);
                        break;
                    case LiveDataKinds.Object:
                        if (!CanName(member.Value.Type, member.Value.Assembly))
                        {
                            Note($"{simple}.{member.Name} was left out: {member.Value.Type} is a nested or generic type, which XAML cannot name.");
                            break;
                        }
                        RequireSetter(simple, member);
                        element.Add(new XElement(PropertyName(name, member.Name), Object(member.Value, memberPath)));
                        break;
                    case LiveDataKinds.List:
                        // XAML adds items to the list an object already holds; a replaceable or fixed list may not be there to add to.
                        if (member.CanWrite || !member.Value.CanAdd)
                            NotCreatable(member.CanWrite ? $"{simple}.{member.Name} is a list with a setter, so a constructed {simple} may hold no list to add to."
                                : $"{simple}.{member.Name} is a list that items cannot be added to.");
                        element.Add(List(member.Value, memberPath, PropertyName(name, member.Name), $"{simple}.{member.Name}"));
                        break;
                }
            }
            return element;
        }

        private XElement List(LiveDataValue list, string path, XName propertyName, string label)
        {
            var element = new XElement(propertyName);
            var items = list.Items ?? [];
            int left = 0;
            for (int index = 0; index < items.Count; index++)
            {
                string itemPath = path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (request.Excluded.Contains(itemPath)) continue;
                var item = items[index];
                switch (item.Kind)
                {
                    case LiveDataKinds.Null:
                        element.Add(new XElement(_xaml + "Null"));
                        break;
                    case LiveDataKinds.Object when CanName(item.Type, item.Assembly):
                        element.Add(Object(item, itemPath));
                        break;
                    case LiveDataKinds.Value when ScalarItem(item) is { } scalar:
                        element.Add(scalar);
                        break;
                    default:
                        left++;
                        break;
                }
            }
            if (left > 0) Note($"{label}: {left} item(s) were left out (nested lists, items that could not be read, or values XAML cannot name).");
            if (list.Count is { } count && count > items.Count) Note($"{label} holds {count} items; the first {items.Count} were captured.");
            return element;
        }

        /// <summary>A plain value as an element of its own type: a string, number, date or flag of the runtime, or an enumeration member. Others are null.</summary>
        private XElement? ScalarItem(LiveDataValue item)
        {
            if (item.Type is not { } type || !CanName(type, item.Assembly)) return null;
            bool runtime = item.Assembly is "System.Private.CoreLib" or "mscorlib" && type.StartsWith("System.", StringComparison.Ordinal) && type.IndexOf('.', 7) < 0;
            if (!runtime && !item.IsEnum) return null;
            var element = new XElement(ElementName(type, item.Assembly), item.Text ?? "");
            // XAML collapses the white space of element text unless told to keep it.
            if (item.Text is { } text && (text.Length != text.Trim().Length || text.Contains("  ", StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)))
                element.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            return element;
        }

        private void RequireSetter(string owner, LiveDataMember member)
        {
            if (!member.CanWrite) NotCreatable($"{owner}.{member.Name} has no public setter.");
        }

        private void NotCreatable(string reason)
        {
            Creatable = false;
            Note(reason);
        }

        private void Note(string note)
        {
            if (_noted.Add(note)) _notes.Add(note);
        }

        public XDocument Finish(XElement root)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "x", Xaml), new XAttribute(XNamespace.Xmlns + "d", Design), new XAttribute(XNamespace.Xmlns + "mc", Compatibility));
            foreach (var (uri, prefix) in _prefixes.OrderBy(pair => pair.Value, StringComparer.Ordinal)) root.Add(new XAttribute(XNamespace.Xmlns + prefix, uri));
            root.Add(new XAttribute(XName.Get("Ignorable", Compatibility), "d"));
            if (!Creatable) root.Add(new XAttribute(XName.Get("IsDesignTimeCreatable", Design), "False"));
            // The declarations go first, then the values, which were set while the members were read.
            var attributes = root.Attributes().ToArray();
            root.ReplaceAttributes(attributes.Where(attribute => attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None)
                .Concat(attributes.Where(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.Namespace == XNamespace.None)));
            return new XDocument(new XComment(Header(Creatable)), root);
        }

        /// <summary>Whether a type can be an element: a named, non-nested, non-generic type in a namespace.</summary>
        public bool CanName(string? type, string? assembly)
        {
            if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(assembly) || type.IndexOfAny(['<', '>', '+', '[', ']', '`', '?', ',', ' ']) >= 0) return false;
            int dot = type.LastIndexOf('.');
            return dot > 0 && dot < type.Length - 1 && type.Split('.').All(IsName);
        }

        private XName ElementName(string type, string? assembly)
        {
            int dot = type.LastIndexOf('.');
            string clrNamespace = type[..dot], local = type[(dot + 1)..];
            // A runtime type is named through mscorlib, which both .NET and .NET Framework XAML resolve.
            string? mapped = assembly is "System.Private.CoreLib" or "mscorlib" ? "mscorlib"
                : string.Equals(assembly, request.ProjectAssembly, StringComparison.OrdinalIgnoreCase) ? null : assembly;
            string uri = "clr-namespace:" + clrNamespace + (mapped is null ? "" : ";assembly=" + mapped);
            if (!_prefixes.ContainsKey(uri)) _prefixes[uri] = ChoosePrefix(clrNamespace, mapped);
            return XName.Get(local, uri);
        }

        private static XName PropertyName(XName owner, string member) => XName.Get(owner.LocalName + "." + member, owner.NamespaceName);

        /// <summary><c>sys</c> for the runtime's System namespace, otherwise the namespace's last part in camel case: <c>viewModels</c>, <c>models</c>.</summary>
        private string ChoosePrefix(string clrNamespace, string? assembly)
        {
            if (clrNamespace == "System" && assembly == "mscorlib" && !_prefixes.ContainsValue("sys")) return "sys";
            string last = clrNamespace[(clrNamespace.LastIndexOf('.') + 1)..];
            string stem = char.ToLowerInvariant(last[0]) + last[1..];
            if (!IsName(stem) || stem.StartsWith("xml", StringComparison.OrdinalIgnoreCase)) stem = "ns";
            string chosen = stem;
            for (int number = 2; Reserved.Contains(chosen, StringComparer.Ordinal) || _prefixes.ContainsValue(chosen); number++) chosen = stem + number.ToString(CultureInfo.InvariantCulture);
            return chosen;
        }

        private static string Simple(string type) => type[(type.LastIndexOf('.') + 1)..];
    }

    private static bool IsName(string name)
    {
        if (name.Length == 0) return false;
        try
        {
            XmlConvert.VerifyNCName(name);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
