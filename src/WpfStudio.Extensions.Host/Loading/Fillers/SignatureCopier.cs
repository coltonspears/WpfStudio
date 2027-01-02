using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// Writes the signatures of one assembly's references again for another assembly, where the same types have other numbers.
/// A type is kept as the bytes that stand for it.
/// </summary>
/// <param name="metadata">The assembly that gets the signatures.</param>
internal sealed class SignatureCopier(MetadataBuilder metadata) : ISignatureTypeProvider<byte[], object?>, ICustomAttributeTypeProvider<byte[]>
{
    private const byte ValueKind = 0x11;
    private const byte ClassKind = 0x12;

    private readonly Dictionary<string, AssemblyReferenceHandle> _assemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(EntityHandle Scope, string Namespace, string Name), TypeReferenceHandle> _types = [];

    // The extension's System.Type can come from another assembly than the one this class would name.
    private readonly HashSet<TypeReferenceHandle> _systemTypes = [];

    private readonly Dictionary<BlobHandle, BlobHandle> _properties = [];
    private MemberReferenceHandle _error;

    /// <summary>
    /// Writes a method's signature.
    /// </summary>
    /// <param name="signature">The signature with its types already copied.</param>
    /// <returns>The signature in the new assembly.</returns>
    public BlobHandle Write(MethodSignature<byte[]> signature) => metadata.GetOrAddBlob(BytesOf(signature));

    /// <summary>
    /// Writes the signature of a property's setter.
    /// </summary>
    /// <param name="value">The property's type.</param>
    /// <returns>The signature in the new assembly.</returns>
    public BlobHandle WriteSetter(byte[] value)
    {
        var setter = BlobOf([(byte)SignatureAttributes.Instance, 1, (byte)PrimitiveTypeCode.Void, .. value]);
        _properties[setter] = BlobOf([(byte)SignatureKind.Property | (byte)SignatureAttributes.Instance, 0, .. value]);

        return setter;
    }

    /// <summary>
    /// The signature of the property that a setter belongs to.
    /// </summary>
    /// <param name="setter">The setter's signature.</param>
    /// <returns>The property's.</returns>
    public BlobHandle PropertyOf(BlobHandle setter) => _properties[setter];

    /// <summary>
    /// The constructor of the error that says something is missing.
    /// </summary>
    /// <returns>The reference to it.</returns>
    public MemberReferenceHandle MissingError()
    {
        if (_error.IsNil)
        {
            _error = metadata.AddMemberReference(
                SystemType(nameof(NotSupportedException)),
                metadata.GetOrAddString(ConstructorInfo.ConstructorName),
                BlobOf([(byte)SignatureAttributes.Instance, 1, (byte)PrimitiveTypeCode.Void, (byte)PrimitiveTypeCode.String]));
        }

        return _error;
    }

    /// <summary>
    /// Writes the signature of a field.
    /// </summary>
    /// <param name="value">The field's type.</param>
    /// <returns>The signature in the new assembly.</returns>
    public BlobHandle WriteField(byte[] value) => BlobOf([(byte)SignatureKind.Field, .. value]);

    /// <summary>
    /// Refers to a type of .NET itself.
    /// </summary>
    /// <param name="name">The type's name in <c>System</c>.</param>
    /// <returns>The reference.</returns>
    public TypeReferenceHandle SystemType(string name) => TypeOf(AssemblyOf("System.Runtime", new Version(4, 0, 0, 0), default), "System", name);

    /// <inheritdoc/>
    public byte[] GetPrimitiveType(PrimitiveTypeCode typeCode) => [(byte)typeCode];

    // No member of Visual Studio has a type of the extension in its signature.
    /// <inheritdoc/>
    public byte[] GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => GetPrimitiveType(PrimitiveTypeCode.Object);

    /// <inheritdoc/>
    public byte[] GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
        [rawTypeKind == ValueKind ? ValueKind : ClassKind, .. Number(CodedIndex.TypeDefOrRefOrSpec(Copy(reader, handle)))];

    /// <inheritdoc/>
    public byte[] GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    /// <inheritdoc/>
    public byte[] GetSZArrayType(byte[] elementType) => [(byte)SignatureTypeCode.SZArray, .. elementType];

    /// <inheritdoc/>
    public byte[] GetArrayType(byte[] elementType, ArrayShape shape)
    {
        var bytes = new BlobBuilder();
        bytes.WriteByte((byte)SignatureTypeCode.Array);
        bytes.WriteBytes(elementType);
        bytes.WriteCompressedInteger(shape.Rank);
        bytes.WriteCompressedInteger(shape.Sizes.Length);
        foreach (var size in shape.Sizes)
        {
            bytes.WriteCompressedInteger(size);
        }

        bytes.WriteCompressedInteger(shape.LowerBounds.Length);
        foreach (var bound in shape.LowerBounds)
        {
            bytes.WriteCompressedSignedInteger(bound);
        }

        return bytes.ToArray();
    }

    /// <inheritdoc/>
    public byte[] GetByReferenceType(byte[] elementType) => [(byte)SignatureTypeCode.ByReference, .. elementType];

    /// <inheritdoc/>
    public byte[] GetPointerType(byte[] elementType) => [(byte)SignatureTypeCode.Pointer, .. elementType];

    /// <inheritdoc/>
    public byte[] GetPinnedType(byte[] elementType) => [(byte)SignatureTypeCode.Pinned, .. elementType];

    /// <inheritdoc/>
    public byte[] GetGenericInstantiation(byte[] genericType, ImmutableArray<byte[]> typeArguments) =>
        [(byte)SignatureTypeCode.GenericTypeInstance, .. genericType, .. Number(typeArguments.Length), .. typeArguments.SelectMany(argument => argument)];

    /// <inheritdoc/>
    public byte[] GetGenericTypeParameter(object? genericContext, int index) => [(byte)SignatureTypeCode.GenericTypeParameter, .. Number(index)];

    /// <inheritdoc/>
    public byte[] GetGenericMethodParameter(object? genericContext, int index) => [(byte)SignatureTypeCode.GenericMethodParameter, .. Number(index)];

    /// <inheritdoc/>
    public byte[] GetFunctionPointerType(MethodSignature<byte[]> signature) => [(byte)SignatureTypeCode.FunctionPointer, .. BytesOf(signature)];

    // A modifier is a bare type number, without the byte in front that says class or value.
    /// <inheritdoc/>
    public byte[] GetModifiedType(byte[] modifier, byte[] unmodifiedType, bool isRequired) =>
        [(byte)(isRequired ? SignatureTypeCode.RequiredModifier : SignatureTypeCode.OptionalModifier), .. modifier.Skip(1), .. unmodifiedType];

    /// <inheritdoc/>
    public byte[] GetSystemType() => [ClassKind, .. Number(CodedIndex.TypeDefOrRefOrSpec(SystemType("Type")))];

    /// <inheritdoc/>
    public bool IsSystemType(byte[] type) => _systemTypes.Any(known => type.AsSpan(1).SequenceEqual(Number(CodedIndex.TypeDefOrRefOrSpec(known))));

    /// <inheritdoc/>
    public byte[] GetTypeFromSerializedName(string? name)
    {
        // An attribute may be given null where it takes a type.
        if (name is null)
        {
            return GetSystemType();
        }

        // The assembly stands behind the first comma.
        var parts = name.Split(',', 2);
        var assembly = parts.Length > 1 ? new AssemblyName(parts[1].Trim()) : new AssemblyName("System.Runtime");
        var names = parts[0].Split('+');
        var dot = names[0].LastIndexOf('.');
        var type = TypeOf(
            AssemblyOf(assembly.Name ?? "", assembly.Version ?? new Version(4, 0, 0, 0), assembly.GetPublicKeyToken()),
            dot < 0 ? "" : names[0][..dot],
            names[0][(dot + 1)..]);

        return [ValueKind, .. Number(CodedIndex.TypeDefOrRefOrSpec(names.Skip(1).Aggregate(type, (outer, nested) => TypeOf(outer, "", nested))))];
    }

    // Nearly every enumeration is a number of four bytes, and the assembly that defines it isn't at hand.
    /// <inheritdoc/>
    public PrimitiveTypeCode GetUnderlyingEnumType(byte[] type) => PrimitiveTypeCode.Int32;

    private static byte[] Number(int value)
    {
        var bytes = new BlobBuilder();
        bytes.WriteCompressedInteger(value);

        return bytes.ToArray();
    }

    private static byte[] BytesOf(MethodSignature<byte[]> signature) =>
    [
        signature.Header.RawValue,
        .. signature.Header.IsGeneric ? Number(signature.GenericParameterCount) : [],
        .. Number(signature.ParameterTypes.Length),
        .. signature.ReturnType,
        .. signature.ParameterTypes.SelectMany(type => type)
    ];

    private BlobHandle BlobOf(byte[] bytes) => metadata.GetOrAddBlob(bytes);

    private TypeReferenceHandle Copy(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        var name = reader.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return TypeOf(Copy(reader, (TypeReferenceHandle)type.ResolutionScope), "", name);
        }

        if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
        {
            return SystemType("Object");
        }

        var assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);

        return TypeOf(
            AssemblyOf(reader.GetString(assembly.Name), assembly.Version, reader.GetBlobBytes(assembly.PublicKeyOrToken)),
            reader.GetString(type.Namespace),
            name);
    }

    private AssemblyReferenceHandle AssemblyOf(string name, Version version, byte[]? token)
    {
        if (!_assemblies.TryGetValue(name, out var handle))
        {
            handle = metadata.AddAssemblyReference(
                metadata.GetOrAddString(name),
                version,
                default,
                token is { Length: 8 } ? metadata.GetOrAddBlob(token) : default,
                default,
                default);
            _assemblies[name] = handle;
        }

        return handle;
    }

    private TypeReferenceHandle TypeOf(EntityHandle scope, string space, string name)
    {
        if (!_types.TryGetValue((scope, space, name), out var handle))
        {
            handle = metadata.AddTypeReference(scope, space.Length == 0 ? default : metadata.GetOrAddString(space), metadata.GetOrAddString(name));
            _types[(scope, space, name)] = handle;
            if (space == "System" && name == "Type")
            {
                _systemTypes.Add(handle);
            }
        }

        return handle;
    }
}
