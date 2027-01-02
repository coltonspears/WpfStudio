using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Host.Loading.Fillers;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Answers requests for Visual Studio's assemblies with WpfStudio's own types.
/// </summary>
public sealed class StandInAssemblies : IStandInAssemblies
{
    // Above every version that an extension could ask for.
    private static readonly Version AnyVersion = new(99, 0, 0, 0);

    private static readonly Lazy<HashSet<string>> s_types = new(ListTypes);

    private readonly ConcurrentDictionary<string, Lazy<Assembly>> _made = new(StringComparer.OrdinalIgnoreCase);
    private readonly AssemblyLoadContext _context = new("Visual Studio stand-ins");

    /// <summary>
    /// The assemblies that hold the stand-ins.
    /// </summary>
    public static IReadOnlyList<Assembly> Sources { get; } = [typeof(Microsoft.VisualStudio.Shell.Package).Assembly, typeof(Microsoft.VisualStudio.Text.ITextBuffer).Assembly];

    /// <summary>
    /// The types that can be found through an assembly of stand-ins.
    /// </summary>
    /// <param name="source">The assembly.</param>
    /// <returns>Its own public types and those that it forwards to the framework, without those inside other types.</returns>
    internal static IEnumerable<Type> TypesOf(Assembly source) => source
        .GetExportedTypes()
        .Concat(source.GetForwardedTypes())
        .Where(type => !type.IsNested);

    /// <inheritdoc/>
    public Assembly? Find(string name) =>
        VisualStudioAssemblies.IsPartOfVisualStudio(name)
            ? _made.GetOrAdd(name, Make).Value
            : null;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, byte[]> FillUp(IEnumerable<string> libraries)
    {
        var missing = new FillerReader(s_types.Value.Contains);
        foreach (var library in libraries.Where(library => IsOwn(Path.GetFileNameWithoutExtension(library))))
        {
            Read(library, missing);
        }

        return missing.Plans.ToDictionary(
            plan => plan.Key,
            plan => ForwarderAssembly.Build(plan.Key, AnyVersion, Sources, plan.Value),
            StringComparer.OrdinalIgnoreCase);
    }

    private static HashSet<string> ListTypes() =>
    [
        .. Sources
            .SelectMany(TypesOf)
            .Select(type => $"{type.Namespace}.{type.Name}")
    ];

    private static bool IsOwn(string name) => !VisualStudioAssemblies.IsPartOfVisualStudio(name) && !PlatformLibraries.IsShared(name);

    private static void Read(string library, FillerReader missing)
    {
        using var file = new PEReader(File.OpenRead(library));
        try
        {
            if (file.HasMetadata)
            {
                missing.Read(file.GetMetadataReader());
            }
        }
        catch (BadImageFormatException)
        {
            // Not a library of .NET, or a damaged one. .NET says so itself when the extension asks for it.
        }
    }

    private Lazy<Assembly> Make(string name) => new(() =>
    {
        using var image = new MemoryStream(ForwarderAssembly.Build(name, AnyVersion, Sources));

        return _context.LoadFromStream(image);
    });
}
