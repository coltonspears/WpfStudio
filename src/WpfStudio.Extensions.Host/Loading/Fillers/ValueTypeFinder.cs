using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// Finds the types that an assembly uses as enumerations or structures. Only its signatures tell them from classes.
/// </summary>
/// <param name="found">Is told each of them.</param>
internal sealed class ValueTypeFinder(Action<TypeReferenceHandle> found) : ISignatureTypeProvider<int, object?>
{
    private const byte ValueKind = 0x11;

    /// <summary>
    /// Goes through every signature of an assembly.
    /// </summary>
    /// <param name="reader">The assembly.</param>
    public void Read(MetadataReader reader)
    {
        foreach (var handle in reader.MemberReferences)
        {
            ReadMember(reader.GetMemberReference(handle));
        }

        foreach (var handle in reader.MethodDefinitions)
        {
            reader.GetMethodDefinition(handle).DecodeSignature(this, null);
        }

        foreach (var handle in reader.FieldDefinitions)
        {
            reader.GetFieldDefinition(handle).DecodeSignature(this, null);
        }

        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.TypeSpec); row++)
        {
            reader.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(row)).DecodeSignature(this, null);
        }

        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.StandAloneSig); row++)
        {
            ReadStandalone(reader.GetStandaloneSignature(MetadataTokens.StandaloneSignatureHandle(row)));
        }
    }

    /// <inheritdoc/>
    public int GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        if (rawTypeKind == ValueKind)
        {
            found(handle);
        }

        return 0;
    }

    /// <inheritdoc/>
    public int GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => 0;

    /// <inheritdoc/>
    public int GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => 0;

    /// <inheritdoc/>
    public int GetPrimitiveType(PrimitiveTypeCode typeCode) => 0;

    /// <inheritdoc/>
    public int GetSZArrayType(int elementType) => 0;

    /// <inheritdoc/>
    public int GetArrayType(int elementType, ArrayShape shape) => 0;

    /// <inheritdoc/>
    public int GetByReferenceType(int elementType) => 0;

    /// <inheritdoc/>
    public int GetPointerType(int elementType) => 0;

    /// <inheritdoc/>
    public int GetPinnedType(int elementType) => 0;

    /// <inheritdoc/>
    public int GetGenericInstantiation(int genericType, ImmutableArray<int> typeArguments) => 0;

    /// <inheritdoc/>
    public int GetGenericTypeParameter(object? genericContext, int index) => 0;

    /// <inheritdoc/>
    public int GetGenericMethodParameter(object? genericContext, int index) => 0;

    /// <inheritdoc/>
    public int GetFunctionPointerType(MethodSignature<int> signature) => 0;

    /// <inheritdoc/>
    public int GetModifiedType(int modifier, int unmodifiedType, bool isRequired) => 0;

    private void ReadMember(MemberReference member)
    {
        if (member.GetKind() == MemberReferenceKind.Method)
        {
            member.DecodeMethodSignature(this, null);
        }
        else
        {
            member.DecodeFieldSignature(this, null);
        }
    }

    private void ReadStandalone(StandaloneSignature signature)
    {
        if (signature.GetKind() == StandaloneSignatureKind.LocalVariables)
        {
            signature.DecodeLocalSignature(this, null);
        }
    }
}
