using System.IO;
using System.Reflection;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Finds libraries that lie deeper in an extension's folder than .NET looks. An extension can rely on Visual Studio to bring a library,
/// as it does with those of F#, and have a copy only for a program of its own.
/// </summary>
/// <param name="folder">The extension's folder.</param>
internal sealed class NestedLibraries(string folder)
{
    private readonly Lazy<ILookup<string, string>> _files = new(() => Directory
        .EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories)
        .ToLookup(file => Path.GetFileNameWithoutExtension(file), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Finds the copy that is closest to the wanted version without being older.
    /// </summary>
    /// <param name="wanted">The library.</param>
    /// <returns>Its file, or null when there is none.</returns>
    public string? Find(AssemblyName wanted)
    {
        // A library without its translations still works.
        if (!string.IsNullOrEmpty(wanted.CultureName))
        {
            return null;
        }

        return _files.Value[wanted.Name ?? ""]
            .Select(file => new Copy(file, VersionOf(file)))
            .Where(copy => copy.Version is not null && (wanted.Version is null || copy.Version >= wanted.Version))
            .MinBy(copy => copy.Version)
            ?.File;
    }

    private static Version? VersionOf(string file)
    {
        try
        {
            return AssemblyName.GetAssemblyName(file).Version;
        }
        catch (Exception error) when (error is BadImageFormatException or IOException)
        {
            // It isn't a library of .NET, or not one that can be read.
            return null;
        }
    }

    private sealed record Copy(string File, Version? Version);
}
