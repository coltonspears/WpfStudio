using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using WpfStudio.Extensions.Host.Loading.Fillers;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Holds a library that several extensions share. It is none of theirs, so that no extension is blamed for what another does with it.
/// </summary>
/// <param name="file">The library.</param>
/// <param name="standIns">Answers for Visual Studio's own assemblies.</param>
internal sealed class SharedLibraryContext(string file, IStandInAssemblies standIns) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(file))
{
    private readonly FilledAssemblies _filled = new(standIns, [file]);

    /// <summary>
    /// Loads the library.
    /// </summary>
    public Assembly LoadLibrary() => LoadFromAssemblyPath(file);

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var library = assemblyName.Name ?? "";

        // Null leaves it to the default context, which asks the extensions.
        return standIns.Find(library) is { } standIn
            ? _filled.Find(library, this) ?? standIn
            : PlatformLibraries.Find(library);
    }
}
