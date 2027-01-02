using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using WpfStudio.Extensions.Host.Loading.Fillers;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Makes an assembly that has no types of its own and sends every request for a type on to the assembly that has it.
/// The runtime accepts only an assembly with the name an extension asked for, and Visual Studio spreads its types over dozens
/// of them, so one stand-in assembly needs such a signpost under each of those names.
/// </summary>
public static class ForwarderAssembly
{
    private const TypeAttributes Forwarder = (TypeAttributes)0x00200000;

    /// <summary>
    /// Makes the assembly.
    /// </summary>
    /// <param name="name">The name it gets.</param>
    /// <param name="version">The version it gets.</param>
    /// <param name="sources">The assemblies whose public types can be found through it.</param>
    /// <returns>The assembly's file.</returns>
    public static byte[] Build(string name, Version version, IEnumerable<Assembly> sources) => Build(name, version, sources, new FillerPlan());

    /// <summary>
    /// Makes the assembly for an extension that also uses types WpfStudio doesn't have.
    /// </summary>
    /// <param name="name">The name it gets.</param>
    /// <param name="version">The version it gets.</param>
    /// <param name="sources">The assemblies whose public types can be found through it.</param>
    /// <param name="fillers">The types to put in the place of those that are missing. A plan is used once.</param>
    /// <returns>The assembly's file.</returns>
    internal static byte[] Build(string name, Version version, IEnumerable<Assembly> sources, FillerPlan fillers)
    {
        var metadata = fillers.Metadata;
        metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        metadata.AddAssembly(metadata.GetOrAddString(name), version, default, default, default, AssemblyHashAlgorithm.None);
        metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        var code = new BlobBuilder();
        new FillerWriter(fillers, code).Write();
        foreach (var source in sources)
        {
            AddForwarders(metadata, source);
        }

        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), code).Serialize(image);

        return image.ToArray();
    }

    private static void AddForwarders(MetadataBuilder metadata, Assembly source)
    {
        var identity = source.GetName();
        var reference = metadata.AddAssemblyReference(
            metadata.GetOrAddString(identity.Name ?? ""), identity.Version ?? new Version(), default, default, default, default);
        foreach (var type in StandInAssemblies.TypesOf(source))
        {
            var forwarder = metadata.AddExportedType(
                TypeAttributes.Public | Forwarder, metadata.GetOrAddString(type.Namespace ?? ""), metadata.GetOrAddString(type.Name), reference, 0);
            AddNested(metadata, type, forwarder);
        }
    }

    private static void AddNested(MetadataBuilder metadata, Type type, ExportedTypeHandle parent)
    {
        foreach (var nested in type.GetNestedTypes())
        {
            var forwarder = metadata.AddExportedType(TypeAttributes.NestedPublic, default, metadata.GetOrAddString(nested.Name), parent, 0);
            AddNested(metadata, nested, forwarder);
        }
    }
}
