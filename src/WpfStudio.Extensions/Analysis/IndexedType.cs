using System.Reflection;
using System.Reflection.Metadata;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// A type in an assembly that is only read, with what is needed to tell whether it has a member.
/// </summary>
/// <param name="reader">The assembly.</param>
/// <param name="handle">The type.</param>
/// <param name="outerMark">What the assembly says of it from outside. Null when it doesn't.</param>
internal sealed class IndexedType(MetadataReader reader, TypeDefinitionHandle handle, SupportAnswer? outerMark)
{
    private readonly TypeDefinition _type = reader.GetTypeDefinition(handle);

    /// <summary>
    /// The type's own mark, or null when it has none.
    /// </summary>
    public SupportAnswer? Mark => outerMark ?? reader.MarkOf(_type.GetCustomAttributes());

    /// <summary>
    /// Whether it is an interface.
    /// </summary>
    public bool IsInterface => _type.Attributes.HasFlag(TypeAttributes.Interface);

    /// <summary>
    /// The types it derives from and implements, as assembly and name. The assembly is empty for one beside it.
    /// </summary>
    public IEnumerable<ApiUse> Parents => _type
        .GetInterfaceImplementations()
        .Select(item => reader.GetInterfaceImplementation(item).Interface)
        .Prepend(_type.BaseType)
        .Select(NameOf)
        .OfType<ApiUse>();

    /// <summary>
    /// What is known about a member that the type has itself, or null when it has none with this name and form.
    /// </summary>
    public SupportAnswer? Find(ApiUse use) => use.Kind switch
    {
        ApiUseKind.Method => FindMethod(use),
        ApiUseKind.Field  => FindField(use.Member),
        _                 => FindByName(use.Member)
    };

    /// <summary>
    /// Whether it has a method with this name but other parameters.
    /// </summary>
    public bool HasOverload(string name) => Methods(name).Any();

    private IEnumerable<MethodDefinition> Methods(string name) => _type
        .GetMethods()
        .Select(reader.GetMethodDefinition)
        .Where(method => reader.StringComparer.Equals(method.Name, name));

    private SupportAnswer? FindMethod(ApiUse use)
    {
        foreach (var method in Methods(use.Member))
        {
            if (TypeNameProvider.TextOf(method.DecodeSignature(TypeNameProvider.Instance, null)) == use.Signature)
            {
                return reader.MarkOf(method.GetCustomAttributes()) ?? MarkOfProperty(use.Member) ?? Mark ?? SupportAnswer.Works;
            }
        }

        return null;
    }

    private SupportAnswer? FindField(string name)
    {
        foreach (var field in _type.GetFields().Select(reader.GetFieldDefinition))
        {
            if (reader.StringComparer.Equals(field.Name, name))
            {
                return reader.MarkOf(field.GetCustomAttributes()) ?? Mark ?? SupportAnswer.Works;
            }
        }

        return null;
    }

    // XAML names a dependency property or event without the ending of the field that declares it.
    private SupportAnswer? FindByName(string name)
    {
        if (FindProperty(name) is { } property)
        {
            return reader.MarkOf(property.GetCustomAttributes()) ?? Mark ?? SupportAnswer.Works;
        }

        var isEvent = _type.GetEvents().Any(item => reader.StringComparer.Equals(reader.GetEventDefinition(item).Name, name));
        if (isEvent || HasOverload($"Get{name}") || HasOverload($"Add{name}Handler"))
        {
            return Mark ?? SupportAnswer.Works;
        }

        return FindField(name) ?? FindField($"{name}Property") ?? FindField($"{name}Event");
    }

    private PropertyDefinition? FindProperty(string name)
    {
        foreach (var property in _type.GetProperties().Select(reader.GetPropertyDefinition))
        {
            if (reader.StringComparer.Equals(property.Name, name))
            {
                return property;
            }
        }

        return null;
    }

    private SupportAnswer? MarkOfProperty(string accessor) =>
        accessor.StartsWith("get_", StringComparison.Ordinal) || accessor.StartsWith("set_", StringComparison.Ordinal)
            ? FindProperty(accessor[4..]) is { } property ? reader.MarkOf(property.GetCustomAttributes()) : null
            : null;

    private ApiUse? NameOf(EntityHandle type)
    {
        if (type.IsNil)
        {
            return null;
        }

        return type.Kind switch
        {
            HandleKind.TypeDefinition    => TypeUse("", TypeNameProvider.NameOf(reader, (TypeDefinitionHandle)type)),
            HandleKind.TypeReference     => TypeUse(TypeNameProvider.AssemblyOf(reader, (TypeReferenceHandle)type), TypeNameProvider.NameOf(reader, (TypeReferenceHandle)type)),
            HandleKind.TypeSpecification => GenericOf((TypeSpecificationHandle)type),
            _                            => null
        };
    }

    private ApiUse? GenericOf(TypeSpecificationHandle type)
    {
        var signature = reader.GetBlobReader(reader.GetTypeSpecification(type).Signature);
        if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
        {
            return null;
        }

        signature.ReadByte();

        return NameOf(signature.ReadTypeHandle());
    }

    private static ApiUse TypeUse(string assembly, string name) => new(assembly, name, "", "", ApiUseKind.Type);
}
