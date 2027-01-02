using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Reads the files inside an assembly without loading it.
/// </summary>
public static class EmbeddedResources
{
    /// <summary>
    /// The files inside an assembly. None for a file without managed code.
    /// </summary>
    public static IReadOnlyList<EmbeddedResource> Read(byte[] assembly)
    {
        try
        {
            using var file = new PEReader(new MemoryStream(assembly));

            return file.HasMetadata ? [.. Read(file, file.GetMetadataReader())] : [];
        }
        catch (BadImageFormatException)
        {
            return [];
        }
    }

    internal static IEnumerable<EmbeddedResource> Read(PEReader file, MetadataReader reader)
    {
        var directory = file.PEHeaders.CorHeader?.ResourcesDirectory.RelativeVirtualAddress ?? 0;
        if (directory == 0)
        {
            yield break;
        }

        foreach (var handle in reader.ManifestResources)
        {
            var resource = reader.GetManifestResource(handle);
            if (!resource.Implementation.IsNil)
            {
                continue;
            }

            var content = file.GetSectionData(directory).GetReader();
            if (resource.Offset > content.Length - 4)
            {
                continue;
            }

            content.Offset = (int)resource.Offset;
            var length = content.ReadInt32();
            if (length >= 0 && length <= content.RemainingBytes)
            {
                yield return new EmbeddedResource(reader.GetString(resource.Name), content.ReadBytes(length));
            }
        }
    }
}
