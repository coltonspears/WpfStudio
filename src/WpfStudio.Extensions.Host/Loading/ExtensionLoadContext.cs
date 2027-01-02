using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Host.Loading.Fillers;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Keeps the libraries of one extension apart from those of the others, so that each can bring its own versions.
/// </summary>
/// <param name="id">The extension's id.</param>
/// <param name="name">The extension's name.</param>
/// <param name="folders">The folders with its libraries, the most important first.</param>
/// <param name="standIns">Answers for Visual Studio's own assemblies.</param>
/// <param name="xamlLibraries">The libraries with XAML, which all extensions share.</param>
/// <param name="isForStudio">Whether the extension is made for WpfStudio, and so works with more of WpfStudio's own libraries.</param>
public sealed class ExtensionLoadContext(
    string id,
    string name,
    IReadOnlyList<string> folders,
    IStandInAssemblies standIns,
    IXamlLibraries xamlLibraries,
    bool isForStudio = false)
    : AssemblyLoadContext(name)
{
    private readonly FilledAssemblies _filled = new(standIns, folders.SelectMany(folder => Directory.EnumerateFiles(folder, "*.dll")));
    private readonly NestedLibraries _nested = new(folders.First());

    /// <summary>
    /// The extension's id.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// The folders with the extension's libraries.
    /// </summary>
    public IReadOnlyList<string> Folders { get; } = folders;

    /// <summary>
    /// Loads one of the extension's libraries.
    /// </summary>
    /// <param name="library">The library's name, its full name or its file.</param>
    /// <returns>The library.</returns>
    /// <exception cref="FileNotFoundException">The extension has no such library.</exception>
    public Assembly LoadOwn(string library)
    {
        var simpleName = library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(library)
            : library.Split(',')[0].Trim();

        return Load(new AssemblyName(simpleName)) ?? throw new FileNotFoundException($"{Name} has no library {simpleName}.", simpleName);
    }

    /// <summary>
    /// Whether the extension brings a library.
    /// </summary>
    /// <param name="library">The library's name.</param>
    /// <returns>True when one of its folders has the file.</returns>
    public bool Has(string library) => FileOf(library) is not null;

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var library = assemblyName.Name ?? "";
        if (standIns.Find(library) is { } standIn)
        {
            return _filled.Find(library, this) ?? standIn;
        }

        var isShared = PlatformLibraries.IsShared(library) || StudioAssemblies.IsShared(library, isForStudio);
        if (!isShared && FileOf(library, assemblyName.CultureName) is { } file)
        {
            return LoadFile(library, file);
        }

        if (PlatformLibraries.Find(library) is { } present)
        {
            return present;
        }

        return _nested.Find(assemblyName) is { } nested ? LoadFile(library, nested) : null;
    }

    /// <inheritdoc/>
    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        foreach (var folder in Folders)
        {
            foreach (var file in new[] { unmanagedDllName, unmanagedDllName + ".dll" })
            {
                var path = Path.Combine(folder, file);
                if (File.Exists(path))
                {
                    return LoadUnmanagedDllFromPath(path);
                }
            }
        }

        return 0;
    }

    internal string? FileOf(string library, string? culture = null)
    {
        var file = library + ".dll";
        foreach (var folder in Folders)
        {
            var path = string.IsNullOrEmpty(culture) ? Path.Combine(folder, file) : Path.Combine(folder, culture, file);
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }
        }

        return null;
    }

    private Assembly LoadFile(string library, string file) =>
        Assemblies.FirstOrDefault(assembly => assembly.Location.Equals(file, StringComparison.OrdinalIgnoreCase))
            ?? xamlLibraries.Find(library, this)
            ?? LoadFromAssemblyPath(file);
}
