using System.Reflection.Metadata;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Finds out which framework an assembly was built for.
/// </summary>
internal static class TargetFramework
{
    private const string AttributeName = "System.Runtime.Versioning.TargetFrameworkAttribute";

    /// <summary>
    /// The framework as the compiler wrote it, or empty text.
    /// </summary>
    public static string Of(MetadataReader reader)
    {
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind == HandleKind.MemberReference
                && reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
                && TypeNameProvider.NameOf(reader, (TypeReferenceHandle)parent) == AttributeName)
            {
                return attribute.DecodeValue(TypeNameProvider.Instance).FixedArguments.FirstOrDefault().Value as string ?? "";
            }
        }

        return "";
    }
}
