using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Lists what an assembly uses from others, without loading it. Besides the tables that name types and members it reads
/// the values of attributes, compiled XAML and XAML kept as text: all three use members that the tables don't name.
/// </summary>
public static class ApiUseReader
{
    /// <summary>
    /// Reads an assembly. Returns null for a file without managed code.
    /// </summary>
    public static AssemblyUse? Read(byte[] assembly)
    {
        try
        {
            using var file = new PEReader(new MemoryStream(assembly));
            if (!file.HasMetadata)
            {
                return null;
            }

            var reader = file.GetMetadataReader();

            return reader.IsAssembly ? Read(file, reader) : null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static AssemblyUse Read(PEReader file, MetadataReader reader)
    {
        var uses = new HashSet<ApiUse>();
        foreach (var handle in reader.TypeReferences)
        {
            uses.Add(TypeUse(reader, handle));
        }

        foreach (var handle in reader.MemberReferences)
        {
            if (ReadMember(reader, reader.GetMemberReference(handle)) is { } use)
            {
                uses.Add(use);
            }
        }

        foreach (var handle in reader.CustomAttributes)
        {
            uses.UnionWith(ReadAttribute(reader, reader.GetCustomAttribute(handle)));
        }

        var name = reader.GetString(reader.GetAssemblyDefinition().Name);
        var files = EmbeddedResources.Read(file, reader).ToList();
        foreach (var markup in files.SelectMany(CompiledXaml.In))
        {
            uses.UnionWith(BamlUseReader.Read(markup, name));
        }

        uses.UnionWith(PlainXamlReader.Read(reader, files).Where(use => !use.Assembly.Equals(name, StringComparison.OrdinalIgnoreCase)));

        return new AssemblyUse(
            name,
            TargetFramework.Of(reader),
            [.. reader.AssemblyReferences.Select(handle => reader.GetString(reader.GetAssemblyReference(handle).Name)).Distinct()],
            [.. uses.Where(use => use.Assembly.Length > 0)]);
    }

    private static ApiUse TypeUse(MetadataReader reader, TypeReferenceHandle handle) =>
        new(TypeNameProvider.AssemblyOf(reader, handle), TypeNameProvider.NameOf(reader, handle), "", "", ApiUseKind.Type);

    private static ApiUse? ReadMember(MetadataReader reader, MemberReference member)
    {
        if (OwnerOf(reader, member.Parent) is not { } handle)
        {
            return null;
        }

        var owner = TypeUse(reader, handle);
        var name = reader.GetString(member.Name);

        return member.GetKind() == MemberReferenceKind.Method
            ? owner with
            {
                Member = name,
                Signature = TypeNameProvider.TextOf(member.DecodeMethodSignature(TypeNameProvider.Instance, null)),
                Kind = ApiUseKind.Method
            }
            : owner with
            {
                Member = name,
                Signature = member.DecodeFieldSignature(TypeNameProvider.Instance, null),
                Kind = ApiUseKind.Field
            };
    }

    // A member of a generic type hangs from a specification such as List<string>, whose first type is the one that has it.
    private static TypeReferenceHandle? OwnerOf(MetadataReader reader, EntityHandle parent)
    {
        if (parent.Kind == HandleKind.TypeReference)
        {
            return (TypeReferenceHandle)parent;
        }

        if (parent.Kind != HandleKind.TypeSpecification)
        {
            return null;
        }

        var signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
        if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
        {
            return null;
        }

        signature.ReadByte();
        var generic = signature.ReadTypeHandle();

        return generic.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)generic : null;
    }

    private static IEnumerable<ApiUse> ReadAttribute(MetadataReader reader, CustomAttribute attribute)
    {
        if (attribute.Constructor.Kind != HandleKind.MemberReference
            || OwnerOf(reader, reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent) is not { } handle)
        {
            return [];
        }

        try
        {
            var owner = TypeUse(reader, handle);

            return
            [
                .. attribute
                    .DecodeValue(TypeNameProvider.Instance)
                    .NamedArguments
                    .Select(argument => argument.Name)
                    .OfType<string>()
                    .Select(name => owner with { Member = name, Kind = ApiUseKind.Name })
            ];
        }
        catch (BadImageFormatException)
        {
            // An enum of another size than four bytes. Its attribute's own constructor is still listed.
            return [];
        }
    }
}
