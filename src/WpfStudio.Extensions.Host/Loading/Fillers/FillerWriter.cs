using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// Writes the types of a plan. They hold no code but for a message that says what is missing.
/// </summary>
/// <param name="plan">The types to write.</param>
/// <param name="code">Gets the code of their methods.</param>
internal sealed class FillerWriter(FillerPlan plan, BlobBuilder code)
{
    private const int NoBody = -1;

    private readonly MetadataBuilder _metadata = plan.Metadata;
    private readonly MethodBodyStreamEncoder _bodies = new(code);
    private readonly List<(EntityHandle Owner, int Count)> _generic = [];

    /// <summary>
    /// Writes them all.
    /// </summary>
    public void Write()
    {
        foreach (var type in plan.Types.Values)
        {
            WriteType(type, default);
        }

        // The table has to be in the order of its owners, in which types and methods mix.
        foreach (var (owner, count) in _generic.OrderBy(entry => CodedIndex.TypeOrMethodDef(entry.Owner)))
        {
            for (var index = 0; index < count; index++)
            {
                _metadata.AddGenericParameter(owner, GenericParameterAttributes.None, _metadata.GetOrAddString($"T{index}"), index);
            }
        }
    }

    // .NET accepts a layout on a structure and refuses it on an enumeration.
    private static TypeAttributes AttributesOf(FillerKind kind, bool isEnumeration) => kind switch
    {
        FillerKind.Interface                => TypeAttributes.Interface | TypeAttributes.Abstract,
        FillerKind.Value when isEnumeration => TypeAttributes.Sealed,
        FillerKind.Value                    => TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
        _                                   => TypeAttributes.Class
    };

    private void WriteType(FillerType type, TypeDefinitionHandle outer)
    {
        var isEnumeration = type.Kind == FillerKind.Value && type.Members.Count == 0;
        var handle = _metadata.AddTypeDefinition(
            AttributesOf(type.Kind, isEnumeration) | (outer.IsNil ? TypeAttributes.Public : TypeAttributes.NestedPublic),
            type.Namespace.Length == 0 ? default : _metadata.GetOrAddString(type.Namespace),
            _metadata.GetOrAddString(type.Name),
            BaseOf(type.Kind, isEnumeration),
            MetadataTokens.FieldDefinitionHandle(_metadata.GetRowCount(TableIndex.Field) + 1),
            MetadataTokens.MethodDefinitionHandle(_metadata.GetRowCount(TableIndex.MethodDef) + 1));
        if (!outer.IsNil)
        {
            _metadata.AddNestedType(handle, outer);
        }

        if (type.Arity > 0)
        {
            _generic.Add((handle, type.Arity));
        }

        if (isEnumeration)
        {
            _metadata.AddFieldDefinition(
                FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName,
                _metadata.GetOrAddString("value__"),
                plan.Signatures.WriteField(plan.Signatures.GetPrimitiveType(PrimitiveTypeCode.Int32)));
        }

        WriteMembers(type);
        WriteSettings(type, handle);
        foreach (var nested in type.Nested.Values)
        {
            WriteType(nested, handle);
        }
    }

    private EntityHandle BaseOf(FillerKind kind, bool isEnumeration) => kind switch
    {
        FillerKind.Interface => default,
        FillerKind.Attribute => plan.Signatures.SystemType("Attribute"),
        FillerKind.Value     => plan.Signatures.SystemType(isEnumeration ? "Enum" : "ValueType"),
        _                    => plan.Signatures.SystemType("Object")
    };

    private void WriteMembers(FillerType type)
    {
        foreach (var member in type.Members)
        {
            // Whoever reads a field of a missing class must not take nothing for a value, so such a field stays away.
            if (member.Kind == FillerMemberKind.Field && type.Kind is FillerKind.Value or FillerKind.Attribute)
            {
                _metadata.AddFieldDefinition(FieldAttributes.Public, _metadata.GetOrAddString(member.Name), member.Signature);
            }
            else if (member.Kind == FillerMemberKind.Method && !(type.Kind == FillerKind.Interface && member.IsStatic))
            {
                WriteMethod(type, member);
            }
        }
    }

    private void WriteMethod(FillerType type, FillerMember member)
    {
        var attributes = MethodAttributes.Public | MethodAttributes.HideBySig;
        if (member.Name == ConstructorInfo.ConstructorName)
        {
            attributes |= MethodAttributes.SpecialName | MethodAttributes.RTSpecialName;
        }
        else if (type.Kind == FillerKind.Interface)
        {
            attributes |= MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.NewSlot;
        }
        else if (member.IsStatic)
        {
            attributes |= MethodAttributes.Static;
        }

        var isQuiet = type.Kind == FillerKind.Attribute && member.Name == ConstructorInfo.ConstructorName;
        var body = type.Kind == FillerKind.Interface ? NoBody : WriteBody(type, isQuiet);
        var method = AddMethod(attributes, member.Name, member.Signature, body);
        if (member.Arity > 0)
        {
            _generic.Add((method, member.Arity));
        }
    }

    private void WriteSettings(FillerType type, TypeDefinitionHandle owner)
    {
        var isFirst = true;
        foreach (var member in type.Members.Where(member => member.Kind == FillerMemberKind.Setting))
        {
            var setter = AddMethod(
                MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName,
                "set_" + member.Name,
                member.Signature,
                WriteBody(type, isQuiet: true));
            var property = _metadata.AddProperty(PropertyAttributes.None, _metadata.GetOrAddString(member.Name), plan.Signatures.PropertyOf(member.Signature));
            _metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Setter, setter);
            if (isFirst)
            {
                _metadata.AddPropertyMap(owner, property);
                isFirst = false;
            }
        }
    }

    private MethodDefinitionHandle AddMethod(MethodAttributes attributes, string name, BlobHandle signature, int body) => _metadata.AddMethodDefinition(
        attributes,
        MethodImplAttributes.IL,
        _metadata.GetOrAddString(name),
        signature,
        body,
        MetadataTokens.ParameterHandle(1));

    private int WriteBody(FillerType type, bool isQuiet)
    {
        var body = new InstructionEncoder(new BlobBuilder());
        if (isQuiet)
        {
            body.OpCode(ILOpCode.Ret);
        }
        else
        {
            body.LoadString(_metadata.GetOrAddUserString($"WpfStudio doesn't have {type.FullName} yet."));
            body.OpCode(ILOpCode.Newobj);
            body.Token(plan.Signatures.MissingError());
            body.OpCode(ILOpCode.Throw);
        }

        return _bodies.AddMethodBody(body);
    }
}
