using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Xaml.TemplateCopy;

/// <summary>
/// What turns serialised framework XAML into a resource for one place in one file. <paramref name="Scope"/> holds the namespace
/// prefixes in scope where the resource goes (<c>""</c> for the default namespace); <paramref name="UsedPrefixes"/> every prefix the file
/// declares anywhere, so a new one shadows nothing. <paramref name="Key"/> null makes a style implicit; a template always has a key.
/// </summary>
public sealed record TemplateCopyMarkupRequest(string WriterXaml, TemplateCopyKind Kind, string TypeName, string? Key,
    IReadOnlyDictionary<string, string> Scope, IReadOnlyCollection<string> UsedPrefixes, string Indent = "", string IndentUnit = "    ", string NewLine = "\n");

/// <summary>
/// The resource's text, every line starting with the request's indent; the declarations the file's root must gain, as
/// <c>(prefix, namespace)</c>; and notes for the change review. <paramref name="Error"/> says why there is no text.
/// </summary>
public sealed record TemplateCopyMarkup(string Text, IReadOnlyList<KeyValuePair<string, string>> AddedNamespaces, IReadOnlyList<string> Notes, string? Error = null);

/// <summary>
/// Rewrites what <c>XamlWriter</c> produces for a template or style so it reads as if written in the target file: the prefixes
/// the file already uses, declarations only where missing, a key and a TargetType, and the file's indentation. Values are kept
/// as written, default ones included, so the copy looks exactly like the original.
/// </summary>
public static partial class TemplateCopyMarkupBuilder
{
    // A prefix inside a value, such as x: in {x:Static SystemColors.HighlightBrushKey} or theme: in theme:ButtonChrome.RenderPressed.
    [GeneratedRegex(@"(?<![\w.:/-])([A-Za-z_][\w.-]*):(?=[A-Za-z_])")]
    private static partial Regex ValuePrefixPattern();

    private const string ThemesNamespace = "clr-namespace:Microsoft.Windows.Themes;assembly=";

    public static TemplateCopyMarkup Build(TemplateCopyMarkupRequest request)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(request.WriterXaml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            root = XDocument.Load(reader).Root ?? throw new XmlException("The copy is empty.");
        }
        catch (XmlException exception)
        {
            return Fail("The copied XAML could not be read: " + exception.Message);
        }
        string expected = request.Kind == TemplateCopyKind.Style ? "Style" : "ControlTemplate";
        if (root.Name.LocalName != expected) return Fail($"Expected a {expected}, but the copy is a {root.Name.LocalName}.");
        if (request.Kind == TemplateCopyKind.Template && string.IsNullOrWhiteSpace(request.Key)) return Fail("A template needs a key.");

        var writerDefault = root.GetDefaultNamespace().NamespaceName;
        if (writerDefault.Length == 0) writerDefault = TemplateCopyTarget.Presentation;
        var scope = request.Scope;
        // Unprefixed names inside values (Property="Border.Background", TargetType="ButtonBase") mean the default namespace, so the
        // copy keeps WPF's as its default; where the file's default is another, the copy declares WPF's on itself.
        bool localDefault = !(scope.TryGetValue("", out var fileDefault) && Equivalent(fileDefault, writerDefault));
        var taken = new HashSet<string>(request.UsedPrefixes.Concat(scope.Keys), StringComparer.Ordinal);
        var mapped = new Dictionary<string, string>(StringComparer.Ordinal);
        var added = new List<KeyValuePair<string, string>>();
        var notes = new List<string>();

        string Prefix(string uri, string preferred, bool attribute = false)
        {
            uri = Normalize(uri);
            if (Equivalent(uri, writerDefault) && !attribute) return "";
            if (mapped.TryGetValue(uri, out var known) && (known.Length > 0 || !attribute)) return known;
            var existing = scope.Where(pair => pair.Key.Length > 0 && Equivalent(pair.Value, uri)).Select(pair => pair.Key)
                .OrderBy(prefix => prefix == preferred ? 0 : 1).ThenBy(prefix => prefix, StringComparer.Ordinal).FirstOrDefault();
            if (existing is null)
            {
                string stem = preferred.Length > 0 ? preferred : uri.StartsWith("clr-namespace:", StringComparison.Ordinal) ? "ns" : "p";
                existing = taken.Contains(stem) ? Enumerable.Range(2, 1000).Select(number => stem + number).First(candidate => !taken.Contains(candidate)) : stem;
                taken.Add(existing);
                added.Add(new(existing, uri));
                if (uri.StartsWith(ThemesNamespace, StringComparison.Ordinal))
                {
                    string assembly = uri[ThemesNamespace.Length..];
                    notes.Add($"The copy uses chrome elements from {assembly}. A .NET project references it already; a .NET Framework project needs a reference to {assembly}.");
                }
            }
            mapped[uri] = existing;
            return existing;
        }
        string WriterPrefix(XElement owner, XNamespace ns) => owner.GetPrefixOfNamespace(ns) ?? "";

        string RewriteValue(XElement owner, string value)
        {
            if (value.StartsWith("{}", StringComparison.Ordinal)) return value;
            return ValuePrefixPattern().Replace(value, match =>
            {
                var prefix = match.Groups[1].Value;
                if (prefix == "xml" || owner.GetNamespaceOfPrefix(prefix) is not { } ns) return match.Value;
                var target = Prefix(ns.NamespaceName, prefix);
                return target.Length == 0 ? "" : target + ":";
            });
        }

        string ElementName(XElement element)
        {
            var prefix = Prefix(element.Name.NamespaceName, WriterPrefix(element, element.Name.Namespace));
            return prefix.Length == 0 ? element.Name.LocalName : prefix + ":" + element.Name.LocalName;
        }
        string AttributeName(XAttribute attribute)
        {
            if (attribute.Name.Namespace == XNamespace.None) return attribute.Name.LocalName;
            if (attribute.Name.Namespace == XNamespace.Xml) return "xml:" + attribute.Name.LocalName;
            var owner = attribute.Parent!;
            return Prefix(attribute.Name.NamespaceName, WriterPrefix(owner, attribute.Name.Namespace), attribute: true) + ":" + attribute.Name.LocalName;
        }

        // The key and TargetType lead the root's attributes, as a person writes them.
        XNamespace language = TemplateCopyTarget.Language;
        string languagePrefix = Prefix(TemplateCopyTarget.Language, "x", attribute: true);
        string typePrefix = Prefix(writerDefault, "");
        var leading = new List<(string Name, string Value)>();
        if (!string.IsNullOrWhiteSpace(request.Key)) leading.Add((languagePrefix + ":Key", request.Key.Trim()));
        leading.Add(("TargetType", "{" + languagePrefix + ":Type " + (typePrefix.Length == 0 ? "" : typePrefix + ":") + request.TypeName + "}"));
        if (localDefault) leading.Add(("xmlns", writerDefault));

        var output = new StringBuilder();
        void Write(XElement element, int depth, IReadOnlyList<(string Name, string Value)> first)
        {
            string indent = request.Indent + string.Concat(Enumerable.Repeat(request.IndentUnit, depth));
            string name = ElementName(element);
            output.Append(indent).Append('<').Append(name);
            foreach (var (attributeName, value) in first) output.Append(' ').Append(attributeName).Append("=\"").Append(EscapeAttribute(value)).Append('"');
            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;
                if (depth == 0 && (attribute.Name == language + "Key" || attribute.Name.Namespace == XNamespace.None && attribute.Name.LocalName == "TargetType")) continue;
                output.Append(' ').Append(AttributeName(attribute)).Append("=\"").Append(EscapeAttribute(RewriteValue(element, attribute.Value))).Append('"');
            }
            var children = element.Nodes().Where(node => node is XElement || node is XText text && (text is XCData || !string.IsNullOrWhiteSpace(text.Value))).ToArray();
            if (children.Length == 0)
            {
                output.Append(" />");
                return;
            }
            if (children.All(node => node is XText))
            {
                output.Append('>').Append(EscapeText(string.Concat(children.Cast<XText>().Select(text => text.Value)))).Append("</").Append(name).Append('>');
                return;
            }
            output.Append('>');
            foreach (var child in children)
            {
                output.Append(request.NewLine);
                if (child is XElement nested) Write(nested, depth + 1, []);
                else output.Append(indent).Append(request.IndentUnit).Append(EscapeText(((XText)child).Value.Trim()));
            }
            output.Append(request.NewLine).Append(indent).Append("</").Append(name).Append('>');
        }
        Write(root, 0, leading);
        return new(output.ToString(), added, notes);
    }

    /// <summary>.NET writes the core library as System.Private.CoreLib, which a project cannot reference; mscorlib resolves on .NET and .NET Framework alike.</summary>
    private static string Normalize(string uri) =>
        uri.Replace(";assembly=System.Private.CoreLib", ";assembly=mscorlib", StringComparison.Ordinal);

    /// <summary>Two namespace names that mean the same types: WPF's presentation names, or one CLR namespace in the core library under its several assembly names.</summary>
    public static bool Equivalent(string left, string right)
    {
        if (left == right) return true;
        if (TemplateCopyTarget.IsPresentationNamespace(left) && TemplateCopyTarget.IsPresentationNamespace(right)) return true;
        static string Core(string uri)
        {
            uri = Normalize(uri);
            foreach (var name in new[] { "System.Runtime", "netstandard" })
                uri = uri.Replace(";assembly=" + name, ";assembly=mscorlib", StringComparison.Ordinal);
            return uri.Replace(" ", "", StringComparison.Ordinal);
        }
        return Core(left) == Core(right);
    }

    private static string EscapeAttribute(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char character in value)
            builder.Append(character switch { '&' => "&amp;", '<' => "&lt;", '"' => "&quot;", '\n' => "&#xA;", '\r' => "&#xD;", '\t' => "&#x9;", _ => character.ToString() });
        return builder.ToString();
    }

    private static string EscapeText(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static TemplateCopyMarkup Fail(string error) => new("", [], [], error);
}
