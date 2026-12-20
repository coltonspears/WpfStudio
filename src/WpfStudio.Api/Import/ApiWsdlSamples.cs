using System.Xml.Linq;

namespace WpfStudio.Api.Import;

/// <summary>
/// Writes sample XML for schema elements and types, as SOAP tools fill in a request: "string" for text, 0 for
/// numbers, false for booleans, ISO dates, an enumeration's first value, one item of a repeated element, the first
/// branch of a choice with a comment naming the others, and optional elements included with a comment that says so.
/// A type that contains itself is not expanded again, and nesting stops at a depth cap; both leave a comment.
/// </summary>
internal sealed class ApiWsdlSamples(ApiWsdlSchemas schemas, ApiWsdlLimits limits)
{
    private static readonly XNamespace Xsd = ApiWsdlLoader.SchemaNamespace;
    /// <summary>WCF's own simple types, whose patterns a plain "string" would not match.</summary>
    private static readonly XNamespace Serialization = "http://schemas.microsoft.com/2003/10/Serialization/";
    // Types and global elements being expanded, kept apart: WCF gives an element and its type the same name.
    private readonly List<XName> _expanding = [];
    private readonly List<XName> _expandingElements = [];
    private int _elements;
    private bool _cut;

    /// <summary>Names of types and elements a declaration refers to that no schema read declares.</summary>
    public SortedSet<string> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>Starts the count of elements for a new body.</summary>
    public void Begin()
    {
        _elements = 0;
        _cut = false;
        _expanding.Clear();
        _expandingElements.Clear();
    }

    /// <summary>The global element with sample content, as a document/literal part names it.</summary>
    public XElement GlobalElement(XName name)
    {
        if (schemas.Elements.TryGetValue(name, out var declaration)) return Global(name, declaration, 0);
        Missing.Add(Describe(name));
        return new XElement(name, Comment($"{name.LocalName} is in no schema that was read"));
    }

    /// <summary>An element named after a part, with the content of the part's type, as rpc parts and document parts declared by type are sent.</summary>
    public XElement OfType(XName name, XName type)
    {
        var element = new XElement(name);
        _elements++;
        Fill(element, type, 1);
        return element;
    }

    /// <summary>A global element, unless it is already being expanded: an element that refers to itself stops at its second appearance.</summary>
    private XElement Global(XName name, ApiWsdlDeclaration declaration, int depth)
    {
        if (_expandingElements.Contains(name))
        {
            _elements++;
            return new XElement(name, Comment($"{name.LocalName} contains itself: not expanded again"));
        }
        _expandingElements.Add(name);
        try
        {
            return Element(name, declaration.Node, declaration.Scope, depth);
        }
        finally
        {
            _expandingElements.RemoveAt(_expandingElements.Count - 1);
        }
    }

    private XElement Element(XName name, XElement declaration, ApiWsdlScope scope, int depth)
    {
        _elements++;
        var element = new XElement(name);
        if (depth >= limits.MaxSampleDepth)
        {
            element.Add(Comment($"more than {limits.MaxSampleDepth} levels deep: left out"));
            return element;
        }
        if (ApiWsdlSchemas.Resolve(declaration, (string?)declaration.Attribute("type"), scope) is { } type) Fill(element, type, depth);
        else if (declaration.Element(Xsd + "complexType") is { } complex) Complex(element, complex, scope, depth, null);
        else if (declaration.Element(Xsd + "simpleType") is { } simple) element.Value = Simple(simple, scope, 0);
        // An element with no type takes anything; it is left empty.
        if (((string?)declaration.Attribute("fixed") ?? (string?)declaration.Attribute("default")) is { } value && !element.HasElements) element.Value = value;
        return element;
    }

    private void Fill(XElement element, XName type, int depth)
    {
        if (type.Namespace == Xsd && type.LocalName == "anyType")
        {
            element.Add(Comment("any content"));
            return;
        }
        if ((Special(type) ?? (type.Namespace == Xsd ? Builtin(type.LocalName) : null)) is { } text)
        {
            element.Value = text;
            return;
        }
        if (schemas.ComplexTypes.TryGetValue(type, out var complex))
        {
            Complex(element, complex.Node, complex.Scope, depth, type);
            return;
        }
        if (schemas.SimpleTypes.TryGetValue(type, out var simple))
        {
            element.Value = Simple(simple.Node, simple.Scope, 0);
            return;
        }
        Missing.Add(Describe(type));
        element.Add(Comment($"type {type.LocalName} is in no schema that was read"));
    }

    private void Complex(XElement element, XElement complexType, ApiWsdlScope scope, int depth, XName? typeName)
    {
        if (typeName is not null)
        {
            if (_expanding.Contains(typeName))
            {
                element.Add(Comment($"{typeName.LocalName} contains itself: not expanded again"));
                return;
            }
            _expanding.Add(typeName);
        }
        try
        {
            Content(element, complexType, scope, depth);
        }
        finally
        {
            if (typeName is not null) _expanding.RemoveAt(_expanding.Count - 1);
        }
    }

    /// <summary>The particles and attributes of a complex type, or of the extension or restriction inside one.</summary>
    private void Content(XElement element, XElement holder, ApiWsdlScope scope, int depth)
    {
        foreach (var child in holder.Elements())
        {
            if (child.Name.Namespace != Xsd) continue;
            switch (child.Name.LocalName)
            {
                case "sequence" or "all" or "choice" or "group":
                    Particle(element, child, scope, depth, false);
                    break;
                case "attribute" or "attributeGroup":
                    Attribute(element, child, scope, 0);
                    break;
                case "simpleContent":
                    SimpleContent(element, child, scope, 0);
                    break;
                case "complexContent":
                    ComplexContent(element, child, scope, depth);
                    break;
            }
        }
    }

    private void ComplexContent(XElement element, XElement complexContent, ApiWsdlScope scope, int depth)
    {
        if (Derivation(complexContent) is not { } derivation) return;
        // An extension adds to its base, whose content comes first; a restriction restates all it keeps.
        if (derivation.Name.LocalName == "extension" && ApiWsdlSchemas.Resolve(derivation, (string?)derivation.Attribute("base"), scope) is { } baseType
            && schemas.ComplexTypes.TryGetValue(baseType, out var declared))
            Complex(element, declared.Node, declared.Scope, depth, baseType);
        Content(element, derivation, scope, depth);
    }

    private void SimpleContent(XElement element, XElement simpleContent, ApiWsdlScope scope, int guard)
    {
        if (Derivation(simpleContent) is not { } derivation) return;
        // A base with simple content of its own brings its attributes too.
        if (guard < 8 && ApiWsdlSchemas.Resolve(derivation, (string?)derivation.Attribute("base"), scope) is { } baseType
            && schemas.ComplexTypes.TryGetValue(baseType, out var declared) && declared.Node.Element(Xsd + "simpleContent") is { } inherited)
            SimpleContent(element, inherited, declared.Scope, guard + 1);
        element.Value = DerivedText(derivation, scope, 0);
        foreach (var child in derivation.Elements()) if (child.Name.Namespace == Xsd) Attribute(element, child, scope, 0);
    }

    private void Particle(XElement parent, XElement particle, ApiWsdlScope scope, int depth, bool optional)
    {
        var (min, max) = Occurs(particle);
        if (max == 0) return;
        optional |= min == 0;
        switch (particle.Name.LocalName)
        {
            case "element":
                ElementParticle(parent, particle, scope, depth, optional, max > 1);
                break;
            case "sequence" or "all":
                foreach (var child in particle.Elements()) if (child.Name.Namespace == Xsd) Particle(parent, child, scope, depth, optional);
                break;
            case "choice":
                var branches = particle.Elements().Where(branch => branch.Name.Namespace == Xsd && branch.Name.LocalName is "element" or "sequence" or "choice" or "group" or "any").ToList();
                if (branches.Count == 0) break;
                if (branches.Count > 1)
                    parent.Add(Comment((optional ? "optional, " : "") + "one of: " + string.Join(", ", branches.Select((branch, index) => BranchName(branch, scope) + (index == 0 ? " (shown)" : "")))));
                Particle(parent, branches[0], scope, depth, optional);
                break;
            case "group":
                if (ApiWsdlSchemas.Resolve(particle, (string?)particle.Attribute("ref"), scope) is not { } name) break;
                if (!schemas.Groups.TryGetValue(name, out var group))
                {
                    Missing.Add(Describe(name));
                    parent.Add(Comment($"group {name.LocalName} is in no schema that was read"));
                    break;
                }
                foreach (var child in group.Node.Elements()) if (child.Name.Namespace == Xsd && child.Name.LocalName is "sequence" or "choice" or "all") Particle(parent, child, group.Scope, depth, optional);
                break;
            case "any":
                parent.Add(Comment(optional ? "optional: any element" : "any element"));
                break;
        }
    }

    private void ElementParticle(XElement parent, XElement particle, ApiWsdlScope scope, int depth, bool optional, bool repeats)
    {
        XName name;
        ApiWsdlDeclaration? global = null;
        var missing = false;
        if (ApiWsdlSchemas.Resolve(particle, (string?)particle.Attribute("ref"), scope) is { } reference)
        {
            name = reference;
            if (!schemas.Elements.TryGetValue(reference, out global))
            {
                Missing.Add(Describe(reference));
                missing = true;
            }
        }
        else
        {
            var form = (string?)particle.Attribute("form");
            var qualified = form is null ? scope.QualifiedElements : form == "qualified";
            if (ApiWsdlSchemas.Name((string?)particle.Attribute("name"), qualified ? scope.TargetNamespace : "") is not { } local) return;
            name = local;
        }
        if (_elements >= limits.MaxSampleElements)
        {
            if (!_cut) parent.Add(Comment($"the rest is left out: the sample has {limits.MaxSampleElements} elements already"));
            _cut = true;
            return;
        }
        if ((optional, repeats) switch { (true, true) => "optional, repeats", (true, false) => "optional", (false, true) => "repeats", _ => null } is { } note) parent.Add(Comment(note));
        parent.Add(missing ? new XElement(name, Comment($"{name.LocalName} is in no schema that was read"))
            : global is not null ? Global(name, global, depth + 1) : Element(name, particle, scope, depth + 1));
    }

    /// <summary>Adds a required attribute, or every required attribute of a group. Optional attributes are left out: a comment cannot say so on an attribute.</summary>
    private void Attribute(XElement element, XElement node, ApiWsdlScope scope, int guard)
    {
        if (node.Name.LocalName == "attributeGroup")
        {
            if (guard < 8 && ApiWsdlSchemas.Resolve(node, (string?)node.Attribute("ref"), scope) is { } groupName && schemas.AttributeGroups.TryGetValue(groupName, out var group))
                foreach (var child in group.Node.Elements()) if (child.Name.Namespace == Xsd) Attribute(element, child, group.Scope, guard + 1);
            return;
        }
        if (node.Name.LocalName != "attribute" || (string?)node.Attribute("use") != "required" && node.Attribute("fixed") is null) return;
        var (declaration, declaredIn) = (node, scope);
        XName name;
        if (ApiWsdlSchemas.Resolve(node, (string?)node.Attribute("ref"), scope) is { } reference)
        {
            name = reference;
            if (schemas.Attributes.TryGetValue(reference, out var global)) (declaration, declaredIn) = (global.Node, global.Scope);
        }
        else
        {
            var form = (string?)node.Attribute("form");
            var qualified = form is null ? scope.QualifiedAttributes : form == "qualified";
            if (ApiWsdlSchemas.Name((string?)node.Attribute("name"), qualified ? scope.TargetNamespace : "") is not { } local) return;
            name = local;
        }
        var value = (string?)node.Attribute("fixed") ?? (string?)declaration.Attribute("fixed") ?? (string?)node.Attribute("default")
            ?? (ApiWsdlSchemas.Resolve(declaration, (string?)declaration.Attribute("type"), declaredIn) is { } type ? TextOf(type, 0)
            : declaration.Element(Xsd + "simpleType") is { } inline ? Simple(inline, declaredIn, 0) : "string");
        if (element.Attribute(name) is null) element.Add(new XAttribute(name, value));
    }

    /// <summary>The sample text of a simple type: its first enumeration value, or a value of the type it restricts, lists or unites.</summary>
    private string Simple(XElement simpleType, ApiWsdlScope scope, int guard)
    {
        if (guard > 16) return "string";
        foreach (var child in simpleType.Elements())
        {
            if (child.Name.Namespace != Xsd) continue;
            switch (child.Name.LocalName)
            {
                case "restriction":
                    return DerivedText(child, scope, guard);
                case "list":
                    // One item stands for the list.
                    if (ApiWsdlSchemas.Resolve(child, (string?)child.Attribute("itemType"), scope) is { } item) return TextOf(item, guard + 1);
                    return child.Element(Xsd + "simpleType") is { } inlineItem ? Simple(inlineItem, scope, guard + 1) : "string";
                case "union":
                    var first = ((string?)child.Attribute("memberTypes"))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (ApiWsdlSchemas.Resolve(child, first, scope) is { } member) return TextOf(member, guard + 1);
                    return child.Element(Xsd + "simpleType") is { } inlineMember ? Simple(inlineMember, scope, guard + 1) : "string";
            }
        }
        return "string";
    }

    /// <summary>The text of a restriction or extension: the first enumeration value, the least allowed value, or a value of its base.</summary>
    private string DerivedText(XElement derivation, ApiWsdlScope scope, int guard)
    {
        if (derivation.Elements(Xsd + "enumeration").Select(facet => (string?)facet.Attribute("value")).FirstOrDefault(value => value is not null) is { } enumeration) return enumeration;
        if ((string?)derivation.Element(Xsd + "minInclusive")?.Attribute("value") is { } least) return least;
        if (ApiWsdlSchemas.Resolve(derivation, (string?)derivation.Attribute("base"), scope) is { } baseType) return TextOf(baseType, guard + 1);
        return derivation.Element(Xsd + "simpleType") is { } inline ? Simple(inline, scope, guard + 1) : "string";
    }

    private string TextOf(XName type, int guard)
    {
        if (Special(type) is { } special) return special;
        if (type.Namespace == Xsd) return Builtin(type.LocalName) ?? "";
        if (guard > 16) return "string";
        if (schemas.SimpleTypes.TryGetValue(type, out var simple)) return Simple(simple.Node, simple.Scope, guard + 1);
        // A complex type with simple content stands for its text where a simple type is expected.
        if (schemas.ComplexTypes.TryGetValue(type, out var complex) && complex.Node.Element(Xsd + "simpleContent") is { } content && Derivation(content) is { } derivation)
            return DerivedText(derivation, complex.Scope, guard + 1);
        Missing.Add(Describe(type));
        return "string";
    }

    private static string? Special(XName type) => type.Namespace != Serialization ? null : type.LocalName switch
    {
        "guid" => "00000000-0000-0000-0000-000000000000",
        "char" => "0",
        "duration" => "PT0S",
        _ => null,
    };

    /// <summary>A value of a built-in XML Schema type; null for anyType, which has no text of its own.</summary>
    private static string? Builtin(string type) => type switch
    {
        "anyType" => null,
        "boolean" => "false",
        "decimal" or "float" or "double" or "integer" or "int" or "long" or "short" or "byte" or "nonNegativeInteger" or "nonPositiveInteger"
            or "unsignedLong" or "unsignedInt" or "unsignedShort" or "unsignedByte" => "0",
        "positiveInteger" => "1",
        "negativeInteger" => "-1",
        "dateTime" or "dateTimeStamp" => "2024-01-01T12:00:00Z",
        "date" => "2024-01-01",
        "time" => "12:00:00",
        "duration" or "dayTimeDuration" => "PT0S",
        "yearMonthDuration" => "P0M",
        "gYear" => "2024",
        "gYearMonth" => "2024-01",
        "gMonth" => "--01",
        "gMonthDay" => "--01-01",
        "gDay" => "---01",
        "base64Binary" or "hexBinary" => "",
        "anyURI" => "https://example.com",
        "language" => "en",
        _ => "string",
    };

    private string BranchName(XElement branch, ApiWsdlScope scope) => branch.Name.LocalName switch
    {
        "element" => (string?)branch.Attribute("name") ?? ApiWsdlSchemas.Resolve(branch, (string?)branch.Attribute("ref"), scope)?.LocalName ?? "an element",
        "group" => ApiWsdlSchemas.Resolve(branch, (string?)branch.Attribute("ref"), scope)?.LocalName ?? "a group",
        "any" => "any element",
        "choice" => "a choice",
        _ => branch.Elements().Where(child => child.Name.Namespace == Xsd).Select(child => BranchName(child, scope)).FirstOrDefault() is { } first ? first + "…" : "a sequence",
    };

    private static XElement? Derivation(XElement content) => content.Elements().FirstOrDefault(child => child.Name == Xsd + "extension" || child.Name == Xsd + "restriction");

    private static (int Min, int Max) Occurs(XElement particle)
    {
        var min = int.TryParse((string?)particle.Attribute("minOccurs"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var least) ? least : 1;
        var maxText = (string?)particle.Attribute("maxOccurs");
        var max = maxText == "unbounded" ? int.MaxValue : int.TryParse(maxText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var most) ? most : 1;
        return (min, max);
    }

    private static string Describe(XName name) => name.NamespaceName.Length == 0 ? name.LocalName : $"{name.LocalName} ({name.NamespaceName})";

    /// <summary>A comment with a space on each side; XML forbids "--" inside one.</summary>
    internal static XComment Comment(string text)
    {
        while (text.Contains("--", StringComparison.Ordinal)) text = text.Replace("--", "- -", StringComparison.Ordinal);
        return new XComment(" " + text + " ");
    }
}
