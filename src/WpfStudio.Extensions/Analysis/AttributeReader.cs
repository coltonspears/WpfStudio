using System.Reflection.Metadata;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Reads the marks that say how well a type or member is supported.
/// </summary>
internal static class AttributeReader
{
    private static readonly string MarkName = typeof(SupportAttribute).FullName ?? "";
    private static readonly string OuterMarkName = typeof(TypeSupportAttribute).FullName ?? "";

    /// <summary>
    /// The mark among the attributes of a type or member. Null when it has none.
    /// </summary>
    /// <param name="reader">The assembly.</param>
    /// <param name="attributes">The attributes.</param>
    public static SupportAnswer? MarkOf(this MetadataReader reader, CustomAttributeHandleCollection attributes) => reader
        .Find(attributes, MarkName)
        .Select(attribute => AnswerOf(attribute, 0))
        .FirstOrDefault();

    /// <summary>
    /// The marks that an assembly has for types whose source doesn't name them, by the full name of the type.
    /// </summary>
    /// <param name="reader">The assembly.</param>
    public static Dictionary<string, SupportAnswer> OuterMarks(this MetadataReader reader)
    {
        var marks = new Dictionary<string, SupportAnswer>(StringComparer.Ordinal);
        if (reader.IsAssembly)
        {
            foreach (var attribute in reader.Find(reader.GetAssemblyDefinition().GetCustomAttributes(), OuterMarkName))
            {
                if (attribute.FixedArguments.FirstOrDefault().Value is string type)
                {
                    marks[type.Split(',').First()] = AnswerOf(attribute, 1);
                }
            }
        }

        return marks;
    }

    private static IEnumerable<CustomAttributeValue<string>> Find(this MetadataReader reader, CustomAttributeHandleCollection attributes, string name) => attributes
        .Select(reader.GetCustomAttribute)
        .Where(attribute => reader.NameOf(attribute) == name)
        .Select(attribute => attribute.DecodeValue(TypeNameProvider.Instance));

    private static SupportAnswer AnswerOf(CustomAttributeValue<string> attribute, int first) => new(
        attribute.FixedArguments.ElementAtOrDefault(first).Value is int support ? (ApiSupport)support : ApiSupport.Works,
        attribute.FixedArguments.ElementAtOrDefault(first + 1).Value as string ?? "");

    private static string NameOf(this MetadataReader reader, CustomAttribute attribute) => attribute.Constructor.Kind switch
    {
        HandleKind.MethodDefinition => TypeNameProvider.NameOf(reader, reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()),
        HandleKind.MemberReference  => reader.NameOf(reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent),
        _                           => ""
    };

    private static string NameOf(this MetadataReader reader, EntityHandle type) => type.Kind switch
    {
        HandleKind.TypeDefinition => TypeNameProvider.NameOf(reader, (TypeDefinitionHandle)type),
        HandleKind.TypeReference  => TypeNameProvider.NameOf(reader, (TypeReferenceHandle)type),
        _                         => ""
    };
}
