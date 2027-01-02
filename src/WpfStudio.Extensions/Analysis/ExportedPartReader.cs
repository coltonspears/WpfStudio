using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Lists what an assembly exports through attributes, without loading it.
/// </summary>
public static class ExportedPartReader
{
    private const string Export = "System.ComponentModel.Composition.ExportAttribute";
    private const string ContentType = "Microsoft.VisualStudio.Utilities.ContentTypeAttribute";
    private const string ViewRole = "Microsoft.VisualStudio.Text.Editor.TextViewRoleAttribute";

    /// <summary>
    /// The parts of an assembly. None for a file without managed code.
    /// </summary>
    public static IReadOnlyList<ExportedPart> Read(byte[] assembly)
    {
        try
        {
            using var file = new PEReader(new MemoryStream(assembly));
            if (!file.HasMetadata)
            {
                return [];
            }

            var reader = file.GetMetadataReader();

            return [.. reader.TypeDefinitions.SelectMany(handle => ReadType(reader, handle))];
        }
        catch (BadImageFormatException)
        {
            return [];
        }
    }

    private static IEnumerable<ExportedPart> ReadType(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var name = TypeNameProvider.NameOf(reader, handle);
        var members = type
            .GetProperties()
            .Select(reader.GetPropertyDefinition)
            .Select(property => ReadPart(reader, name, reader.GetString(property.Name), property.GetCustomAttributes()))
            .Concat(type
                .GetFields()
                .Select(reader.GetFieldDefinition)
                .Select(field => ReadPart(reader, name, reader.GetString(field.Name), field.GetCustomAttributes())));

        return members
            .Prepend(ReadPart(reader, name, "", type.GetCustomAttributes()))
            .OfType<ExportedPart>();
    }

    private static ExportedPart? ReadPart(MetadataReader reader, string type, string member, CustomAttributeHandleCollection attributes)
    {
        var contracts = new List<string>();
        var contentTypes = new List<string>();
        var roles = new List<string>();
        foreach (var handle in attributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            switch (NameOf(reader, attribute))
            {
                case Export:
                    contracts.Add(FirstArgument(attribute) ?? type);
                    break;
                case ContentType:
                    contentTypes.Add(FirstArgument(attribute) ?? "");
                    break;
                case ViewRole:
                    roles.Add(FirstArgument(attribute) ?? "");
                    break;
            }
        }

        return contracts.Count == 0 ? null : new ExportedPart(type, member, contracts, contentTypes, roles);
    }

    private static string NameOf(MetadataReader reader, CustomAttribute attribute) =>
        attribute.Constructor.Kind == HandleKind.MemberReference
        && reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
            ? TypeNameProvider.NameOf(reader, (TypeReferenceHandle)parent)
            : "";

    // A type is written with its assembly, which says nothing here.
    private static string? FirstArgument(CustomAttribute attribute)
    {
        try
        {
            var value = attribute.DecodeValue(TypeNameProvider.Instance).FixedArguments.FirstOrDefault().Value as string;

            return value?.Split(',').First();
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }
}
