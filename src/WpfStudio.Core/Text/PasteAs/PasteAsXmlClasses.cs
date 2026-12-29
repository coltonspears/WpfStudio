using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Text.PasteAs;

/// <summary>
/// Edit › Paste as › XML as C# classes: classes with which <c>XmlSerializer</c> reads and writes documents like the sample on the
/// clipboard. Elements of one name are one class, with everything that any of them has. An element that only holds repeated
/// elements becomes a list, and a value gets the type that every sample of it fits.
/// </summary>
public static class PasteAsXmlClasses
{
    private const string Schema = "http://www.w3.org/2001/XMLSchema-instance";

    public static (string? Code, IReadOnlyList<string> Usings, string? Refusal) Generate(string xml)
    {
        if (xml.Trim().Length == 0) return (null, [], "The clipboard holds no XML. Copy an XML sample and try again.");
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml.Trim()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            root = XDocument.Load(reader).Root!;
        }
        catch (XmlException exception)
        {
            return (null, [], "The clipboard does not hold XML: " + exception.Message);
        }

        var samples = root.DescendantsAndSelf().GroupBy(element => element.Name).ToDictionary(group => group.Key, group => group.ToArray());
        var classes = new List<XName>();
        var names = new Dictionary<XName, string>();
        Visit(root.Name, isRoot: true);
        if (classes.Count == 0) return (null, [], "The XML on the clipboard is a single value, with nothing to generate a class for.");

        var code = new StringBuilder();
        foreach (var name in classes) Write(code, name, samples, names, name == root.Name);
        var usings = new List<string> { "System.Xml.Serialization" };
        if (code.ToString().Contains("List<", StringComparison.Ordinal)) usings.Insert(0, "System.Collections.Generic");
        if (code.ToString().Contains("DateTime", StringComparison.Ordinal) || code.ToString().Contains("Guid ", StringComparison.Ordinal)) usings.Insert(0, "System");
        return (code.ToString().TrimEnd('\n'), usings, null);

        // Finds the classes in the order a reader meets them.
        void Visit(XName name, bool isRoot)
        {
            if (names.ContainsKey(name) || !IsClass(samples[name])) return;
            if (isRoot || ItemOf(samples[name]) is null)
            {
                names[name] = Unique(Identifier(name.LocalName), names.Values);
                classes.Add(name);
            }
            foreach (var child in samples[name].SelectMany(element => element.Elements()).Select(element => element.Name).Distinct()) Visit(child, isRoot: false);
        }
    }

    private static bool IsClass(XElement[] samples) => samples.Any(element => element.HasElements || Attributes(element).Any());

    /// <summary>The name of the elements that an element repeats, when it holds nothing else and is there once itself.</summary>
    private static XName? ItemOf(XElement[] samples)
    {
        if (samples.Any(element => Attributes(element).Any() || HasText(element) || element.Parent?.Elements(element.Name).Skip(1).Any() == true)) return null;
        return samples.SelectMany(element => element.Elements()).Select(element => element.Name).Distinct().ToArray() is [var only] && samples.Any(element => element.Elements().Skip(1).Any()) ? only : null;
    }

    private static void Write(StringBuilder code, XName name, Dictionary<XName, XElement[]> all, Dictionary<XName, string> classes, bool isRoot)
    {
        var samples = all[name];
        var className = classes[name];
        var space = name.NamespaceName;
        if (code.Length > 0) code.Append('\n');
        if (space.Length > 0) code.Append(CultureInfo.InvariantCulture, $"[XmlType(AnonymousType = true, Namespace = {Literal(space)})]\n");
        if (isRoot) code.Append(CultureInfo.InvariantCulture, $"[XmlRoot({Literal(name.LocalName)}{(space.Length > 0 ? $", Namespace = {Literal(space)}" : "")})]\n");
        code.Append(CultureInfo.InvariantCulture, $"public class {className}\n{{\n");

        // A member may not have the name of its class.
        var taken = new HashSet<string>(StringComparer.Ordinal) { className };
        var first = true;
        foreach (var attribute in samples.SelectMany(Attributes).Select(attribute => attribute.Name).Distinct())
        {
            var values = samples.Select(element => element.Attribute(attribute)?.Value).ToArray();
            var place = attribute.NamespaceName.Length > 0 ? $", Namespace = {Literal(attribute.NamespaceName)}" : "";
            Member($"[XmlAttribute({Literal(attribute.LocalName)}{place})]", ValueType([.. values.OfType<string>()]), attribute.LocalName, optional: values.Contains(null));
        }
        foreach (var child in samples.SelectMany(element => element.Elements()).Select(element => element.Name).Distinct())
        {
            var elements = all[child];
            var place = child.NamespaceName != space ? $", Namespace = {Literal(child.NamespaceName)}" : "";
            var type = classes.TryGetValue(child, out var known) ? known : ValueType([.. elements.Select(element => element.Value)]);
            var optional = samples.Any(element => element.Element(child) is null);
            if (samples.Any(element => element.Elements(child).Skip(1).Any())) Member($"[XmlElement({Literal(child.LocalName)}{place})]", $"List<{type}>", child.LocalName, optional: false);
            else if (known is null && ItemOf(elements) is { } item)
            {
                var itemPlace = item.NamespaceName != space ? $", Namespace = {Literal(item.NamespaceName)}" : "";
                var itemType = classes.TryGetValue(item, out var itemClass) ? itemClass : ValueType([.. all[item].Select(element => element.Value)]);
                Member($"[XmlArray({Literal(child.LocalName)}{place})]\n    [XmlArrayItem({Literal(item.LocalName)}{itemPlace})]", $"List<{itemType}>", child.LocalName, optional: false);
            }
            else Member($"[XmlElement({Literal(child.LocalName)}{place})]", type, child.LocalName, optional);
        }
        if (samples.Any(HasText)) Member("[XmlText]", samples.Any(element => element.HasElements) ? "string" : ValueType([.. samples.Select(element => element.Value)]), "Value", optional: samples.Any(element => !HasText(element)));
        code.Append("}\n");

        void Member(string attributes, string type, string source, bool optional)
        {
            if (!first) code.Append('\n');
            first = false;
            var member = Unique(Identifier(source), taken);
            taken.Add(member);
            var isValue = type is "bool" or "int" or "long" or "decimal" or "double" or "DateTime" or "Guid";
            var initial = isValue ? "" : type == "string" ? optional ? "" : " = \"\";" : optional ? "" : " = new();";
            code.Append(CultureInfo.InvariantCulture, $"    {attributes}\n    public {type}{(optional && !isValue ? "?" : "")} {member} {{ get; set; }}{initial}\n");
            // How XmlSerializer tells a value that is missing from one that is 0.
            if (optional && isValue && attributes != "[XmlText]") code.Append(CultureInfo.InvariantCulture, $"\n    [XmlIgnore]\n    public bool {member}Specified {{ get; set; }}\n");
        }
    }

    private static IEnumerable<XAttribute> Attributes(XElement element) => element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.NamespaceName != Schema);

    private static bool HasText(XElement element) => element.Nodes().OfType<XText>().Any(text => text.Value.Trim().Length > 0);

    /// <summary>The type all of these fit when they are written back as they were read: 007 is text, not a number.</summary>
    private static string ValueType(string[] values)
    {
        if (values.Length == 0 || values.Any(value => value.Trim().Length == 0)) return "string";
        var trimmed = values.Select(value => value.Trim()).ToArray();
        if (trimmed.All(value => value is "true" or "false")) return "bool";
        if (trimmed.All(IsPlainNumber))
        {
            if (trimmed.All(value => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))) return "int";
            if (trimmed.All(value => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))) return "long";
            if (trimmed.All(value => decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))) return "decimal";
            if (trimmed.All(value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))) return "double";
        }
        if (trimmed.All(value => value.Length >= 19 && value[4] == '-' && value[10] == 'T' && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))) return "DateTime";
        return trimmed.All(value => Guid.TryParseExact(value, "D", out _)) ? "Guid" : "string";
    }

    private static bool IsPlainNumber(string value)
    {
        var digits = value.StartsWith('-') ? value[1..] : value;
        return digits.Length > 0 && char.IsAsciiDigit(digits[0]) && (digits[0] != '0' || digits.Length == 1 || digits[1] is '.' or 'e' or 'E');
    }

    // "first-name" → "FirstName"
    private static string Identifier(string name)
    {
        var result = new StringBuilder();
        var upper = true;
        foreach (var letter in name)
        {
            if (!char.IsLetterOrDigit(letter))
            {
                upper = true;
                continue;
            }
            result.Append(upper ? char.ToUpperInvariant(letter) : letter);
            upper = false;
        }
        if (result.Length == 0 || char.IsDigit(result[0])) result.Insert(0, '_');
        return result.ToString();
    }

    private static string Unique(string name, IEnumerable<string> taken)
    {
        var others = taken.ToHashSet(StringComparer.Ordinal);
        if (others.Contains(name)) name += "Value";
        var result = name;
        for (int number = 2; others.Contains(result); number++) result = name + number.ToString(CultureInfo.InvariantCulture);
        return result;
    }

    private static string Literal(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
