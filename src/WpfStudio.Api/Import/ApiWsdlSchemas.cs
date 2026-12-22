using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Api.Import;

/// <summary>Where a schema declaration sits: the namespace its names belong to, and whether its local elements and attributes are qualified.</summary>
/// <param name="Chameleon">An included schema without a namespace of its own: unprefixed names in it mean the including schema's namespace.</param>
internal sealed record ApiWsdlScope(string TargetNamespace, bool QualifiedElements, bool QualifiedAttributes, bool Chameleon);

/// <summary>A global declaration and the schema it is in.</summary>
internal sealed record ApiWsdlDeclaration(XElement Node, ApiWsdlScope Scope);

/// <summary>Every global declaration of the schemas a WSDL brought, by qualified name. The first declaration of a name wins.</summary>
internal sealed class ApiWsdlSchemas
{
    private static readonly XNamespace Xsd = ApiWsdlLoader.SchemaNamespace;

    public ApiWsdlSchemas(IEnumerable<(XElement Schema, string? ChameleonNamespace)> schemas)
    {
        foreach (var (schema, chameleon) in schemas) Add(schema, chameleon);
    }

    public Dictionary<XName, ApiWsdlDeclaration> Elements { get; } = [];
    public Dictionary<XName, ApiWsdlDeclaration> ComplexTypes { get; } = [];
    public Dictionary<XName, ApiWsdlDeclaration> SimpleTypes { get; } = [];
    public Dictionary<XName, ApiWsdlDeclaration> Groups { get; } = [];
    public Dictionary<XName, ApiWsdlDeclaration> AttributeGroups { get; } = [];
    public Dictionary<XName, ApiWsdlDeclaration> Attributes { get; } = [];

    private void Add(XElement schema, string? chameleon)
    {
        var target = (string?)schema.Attribute("targetNamespace");
        var scope = new ApiWsdlScope(target ?? chameleon ?? "", (string?)schema.Attribute("elementFormDefault") == "qualified",
            (string?)schema.Attribute("attributeFormDefault") == "qualified", target is null && chameleon is not null);
        // A redefine's new definitions sit inside it; they are read like the schema's own, ahead of the ones they replace.
        foreach (var child in schema.Elements(Xsd + "redefine").Elements().Concat(schema.Elements()))
        {
            if (child.Name.Namespace != Xsd || Name((string?)child.Attribute("name"), scope.TargetNamespace) is not { } name) continue;
            var table = child.Name.LocalName switch
            {
                "element" => Elements,
                "complexType" => ComplexTypes,
                "simpleType" => SimpleTypes,
                "group" => Groups,
                "attributeGroup" => AttributeGroups,
                "attribute" => Attributes,
                _ => null,
            };
            table?.TryAdd(name, new ApiWsdlDeclaration(child, scope));
        }
    }

    /// <summary>The name a qualified name written in a document stands for, such as <c>tns:Order</c>, read with the prefixes in scope at <paramref name="at"/>; null when it is empty or its prefix is not declared.</summary>
    public static XName? Resolve(XElement at, string? written, ApiWsdlScope? scope = null)
    {
        if (string.IsNullOrWhiteSpace(written)) return null;
        written = written.Trim();
        var colon = written.IndexOf(':', StringComparison.Ordinal);
        var ns = colon < 0 ? at.GetDefaultNamespace() : at.GetNamespaceOfPrefix(written[..colon]);
        if (ns is null) return null;
        if (ns == XNamespace.None && scope is { Chameleon: true }) ns = scope.TargetNamespace;
        return Name(written[(colon + 1)..], ns.NamespaceName);
    }

    /// <summary>The name, or null when it is not a valid XML name.</summary>
    public static XName? Name(string? local, string ns)
    {
        if (string.IsNullOrWhiteSpace(local)) return null;
        try
        {
            return XName.Get(local.Trim(), ns);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
