using System.Reflection;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Loading;

/// <summary>
/// The folder of an extension with libraries that have nothing in them but a version.
/// </summary>
internal sealed class LibraryFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfstudio-libraries-");

    /// <summary>
    /// The folder's path.
    /// </summary>
    public string Path => _folder.FullName;

    /// <summary>
    /// Puts a library into the folder.
    /// </summary>
    /// <param name="place">Where it goes, as a path within the folder.</param>
    /// <param name="version">Its version.</param>
    /// <returns>The library's full path.</returns>
    public string Add(string place, string version)
    {
        var file = PathOf(place);
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        File.WriteAllBytes(file, SampleExtension.Compile(name, $"""[assembly: System.Reflection.AssemblyVersion("{version}")]"""));

        return file;
    }

    /// <summary>
    /// Puts a file into the folder that isn't a library.
    /// </summary>
    /// <param name="place">Where it goes, as a path within the folder.</param>
    public void AddOther(string place) => File.WriteAllBytes(PathOf(place), [1, 2, 3, 4]);

    /// <summary>
    /// The name by which code asks for a library.
    /// </summary>
    /// <param name="name">The library.</param>
    /// <param name="version">The version that is wanted.</param>
    public static AssemblyName Wanted(string name, string? version = null) => new(name)
    {
        Version = version is null ? null : new Version(version)
    };

    /// <inheritdoc/>
    public void Dispose()
    {
        // A library that a test has loaded stays loaded until the process ends, and with it its file.
        try
        {
            _folder.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string PathOf(string place)
    {
        var file = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, place));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file) ?? Path);

        return file;
    }
}
