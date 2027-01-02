using System.Reflection.Metadata;
using WpfStudio.Extensions.Analysis;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// Collects what an extension uses of types that Visual Studio has and WpfStudio doesn't. All that is known of such a type
/// is what the extension's own libraries say when they refer to it.
/// </summary>
/// <param name="isKnown">Whether WpfStudio has a type, by its full name.</param>
internal sealed class FillerReader(Func<string, bool> isKnown)
{
    private readonly Dictionary<TypeReferenceHandle, Target?> _targets = [];

    /// <summary>
    /// What was found, by the name of the assembly that should have it.
    /// </summary>
    public Dictionary<string, FillerPlan> Plans { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds what one library uses.
    /// </summary>
    /// <param name="reader">The library.</param>
    public void Read(MetadataReader reader)
    {
        _targets.Clear();
        var isComplete = true;
        foreach (var handle in reader.TypeReferences)
        {
            isComplete &= TargetOf(reader, handle) is null;
        }

        if (isComplete)
        {
            return;
        }

        ReadKinds(reader);
        foreach (var handle in reader.MemberReferences)
        {
            ReadMember(reader, reader.GetMemberReference(handle));
        }

        foreach (var handle in reader.CustomAttributes)
        {
            ReadAttribute(reader, reader.GetCustomAttribute(handle));
        }
    }

    private Target? TargetOf(MetadataReader reader, TypeReferenceHandle handle)
    {
        if (!_targets.TryGetValue(handle, out var target))
        {
            target = FindTarget(reader, handle);
            _targets[handle] = target;
        }

        return target;
    }

    private Target? FindTarget(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        var name = reader.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            // A type nested in one that WpfStudio has can't be added to it.
            if (TargetOf(reader, (TypeReferenceHandle)type.ResolutionScope) is not { } outer)
            {
                return null;
            }

            if (!outer.Type.Nested.TryGetValue(name, out var nested))
            {
                nested = new FillerType("", name, outer.Type);
                outer.Type.Nested[name] = nested;
            }

            return outer with { Type = nested };
        }

        if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
        {
            return null;
        }

        var assembly = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name);
        var space = reader.GetString(type.Namespace);
        var fullName = $"{space}.{name}";
        if (!VisualStudioAssemblies.IsPartOfVisualStudio(assembly) || isKnown(fullName))
        {
            return null;
        }

        if (!Plans.TryGetValue(assembly, out var plan))
        {
            plan = new FillerPlan();
            Plans[assembly] = plan;
        }

        if (!plan.Types.TryGetValue(fullName, out var top))
        {
            top = new FillerType(space, name, null);
            plan.Types[fullName] = top;
        }

        return new Target(plan, top);
    }

    // A member of a generic type hangs from a specification such as List<string>, whose first type is the one that has it.
    private Target? TargetOf(MetadataReader reader, EntityHandle handle)
    {
        if (handle.Kind == HandleKind.TypeReference)
        {
            return TargetOf(reader, (TypeReferenceHandle)handle);
        }

        if (handle.Kind != HandleKind.TypeSpecification)
        {
            return null;
        }

        var signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
        if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
        {
            return null;
        }

        signature.ReadByte();
        var generic = signature.ReadTypeHandle();

        return generic.Kind == HandleKind.TypeReference ? TargetOf(reader, (TypeReferenceHandle)generic) : null;
    }

    private void ReadKinds(MetadataReader reader)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (TargetOf(reader, type.BaseType) is { } parent)
            {
                parent.Type.Kind = IsNamedAttribute(parent.Type) ? FillerKind.Attribute : FillerKind.Class;
            }

            foreach (var implementation in type.GetInterfaceImplementations())
            {
                if (TargetOf(reader, reader.GetInterfaceImplementation(implementation).Interface) is { } contract)
                {
                    contract.Type.Kind = FillerKind.Interface;
                }
            }
        }

        new ValueTypeFinder(handle =>
        {
            if (TargetOf(reader, handle) is { } value)
            {
                value.Type.Kind = FillerKind.Value;
            }
        }).Read(reader);
    }

    private static bool IsNamedAttribute(FillerType type) => type.Name.EndsWith("Attribute", StringComparison.Ordinal);

    private void ReadMember(MetadataReader reader, MemberReference member)
    {
        if (TargetOf(reader, member.Parent) is not { } target)
        {
            return;
        }

        var name = reader.GetString(member.Name);
        if (member.GetKind() == MemberReferenceKind.Field)
        {
            var type = member.DecodeFieldSignature(target.Plan.Signatures, null);
            target.Type.Members.Add(new FillerMember(name, FillerMemberKind.Field, target.Plan.Signatures.WriteField(type)));

            return;
        }

        var signature = member.DecodeMethodSignature(target.Plan.Signatures, null);
        target.Type.Members.Add(new FillerMember(
            name,
            FillerMemberKind.Method,
            target.Plan.Signatures.Write(signature),
            !signature.Header.IsInstance,
            signature.GenericParameterCount));
    }

    private void ReadAttribute(MetadataReader reader, CustomAttribute attribute)
    {
        if (attribute.Constructor.Kind != HandleKind.MemberReference
            || TargetOf(reader, reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent) is not { } target)
        {
            return;
        }

        target.Type.Kind = FillerKind.Attribute;
        try
        {
            foreach (var argument in attribute.DecodeValue(target.Plan.Signatures).NamedArguments)
            {
                target.Type.Members.Add(argument.Kind == CustomAttributeNamedArgumentKind.Field
                    ? new FillerMember(argument.Name ?? "", FillerMemberKind.Field, target.Plan.Signatures.WriteField(argument.Type))
                    : new FillerMember(argument.Name ?? "", FillerMemberKind.Setting, target.Plan.Signatures.WriteSetter(argument.Type)));
            }
        }
        catch (BadImageFormatException)
        {
            // An enumeration of another size than four bytes. The attribute stays without what it was given.
        }
    }

    private sealed record Target(FillerPlan Plan, FillerType Type);
}
