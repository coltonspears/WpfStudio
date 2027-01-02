using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// The libraries of every extension that runs.
/// </summary>
public sealed class ExtensionAssemblies : IExtensionAssemblies, IXamlLibraries
{
    private readonly IStandInAssemblies _standIns;
    private readonly Lock _gate = new();
    private readonly List<ExtensionLoadContext> _contexts = [];
    private readonly Dictionary<string, Assembly?> _shared = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Starts to answer requests for assemblies.
    /// </summary>
    /// <param name="standIns">Answers for Visual Studio's own assemblies.</param>
    public ExtensionAssemblies(IStandInAssemblies standIns)
    {
        _standIns = standIns;
        // XAML names assemblies as text, and WPF looks those up in the default context whichever extension the XAML is from.
        AssemblyLoadContext.Default.Resolving += (_, name) => Resolve(name.Name ?? "");
    }

    /// <inheritdoc/>
    public ExtensionLoadContext Add(ExtensionIndex extension, string folder)
    {
        var folders = new List<string> { folder };
        folders.AddRange(extension.Registration.ProbingFolders.Select(sub => Path.GetFullPath(Path.Combine(folder, sub))).Where(Directory.Exists));
        // A package may lie in a folder of its own, with its libraries beside it.
        folders.AddRange(extension.Registration.Packages
            .Select(package => package.Assembly)
            .Concat(extension.StudioLibraries)
            .Concat(extension.ModelLibraries)
            .Select(library => Path.GetDirectoryName(Path.Combine(folder, library)))
            .OfType<string>()
            .Where(Directory.Exists));
        var context = new ExtensionLoadContext(
            extension.Manifest.Id,
            extension.Manifest.DisplayName,
            [.. folders.Distinct(StringComparer.OrdinalIgnoreCase)],
            _standIns,
            this,
            isForStudio: extension.StudioLibraries.Count > 0);
        lock (_gate)
        {
            _contexts.Add(context);
        }

        return context;
    }

    /// <inheritdoc/>
    public Assembly? Find(string name, ExtensionLoadContext asker)
    {
        lock (_gate)
        {
            if (_shared.TryGetValue(name, out var known))
            {
                return known;
            }

            // WPF finds XAML by the assembly's name alone, so a second copy of the same library would get the first one's XAML.
            var copies = _contexts
                .Select(context => context.FileOf(name))
                .OfType<string>()
                .ToList();
            var library = copies.Count > 1 && HasXaml(copies[0])
                ? new SharedLibraryContext(copies.MaxBy(file => AssemblyName.GetAssemblyName(file).Version) ?? copies[0], _standIns).LoadLibrary()
                : null;
            _shared[name] = library;

            return library;
        }
    }

    private static bool HasXaml(string file)
    {
        using var image = new PEReader(File.OpenRead(file));
        if (!image.HasMetadata)
        {
            return false;
        }

        var metadata = image.GetMetadataReader();

        return metadata.ManifestResources.Any(handle =>
            metadata.GetString(metadata.GetManifestResource(handle).Name).EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase));
    }

    private Assembly? Resolve(string name)
    {
        if (_standIns.Find(name) is { } standIn)
        {
            return standIn;
        }

        ExtensionLoadContext? owner;
        lock (_gate)
        {
            owner = _contexts.FirstOrDefault(context => context.Assemblies.Any(assembly => name.Equals(assembly.GetName().Name, StringComparison.OrdinalIgnoreCase)))
                ?? _contexts.FirstOrDefault(context => context.Has(name));
        }

        return owner?.LoadOwn(name);
    }
}
