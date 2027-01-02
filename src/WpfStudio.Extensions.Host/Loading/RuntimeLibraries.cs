using System.IO;
using System.Text.Json;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Lists the libraries of the .NET that runs the process. They are read from the lists that .NET itself starts with, because where the
/// files are doesn't tell them apart: a release of WpfStudio brings .NET and has its files beside its own.
/// </summary>
internal static class RuntimeLibraries
{
    private static readonly string[] Packs = ["Microsoft.NETCore.App.Runtime.", "Microsoft.WindowsDesktop.App.Runtime."];

    /// <summary>
    /// The names of the libraries.
    /// </summary>
    /// <returns>Each name without its ending.</returns>
    public static IReadOnlyList<string> List()
    {
        var files = AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string ?? "";

        return
        [
            .. files
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(file => NamesIn(File.ReadAllBytes(file)))
        ];
    }

    /// <summary>
    /// The names of .NET's libraries in one such list.
    /// </summary>
    /// <param name="list">A file that ends in .deps.json.</param>
    /// <returns>Each name without its ending. Empty when the list is of something else.</returns>
    public static IReadOnlyList<string> NamesIn(byte[] list)
    {
        using var document = JsonDocument.Parse(list);

        return
        [
            .. document.RootElement
                .GetProperty("targets")
                .EnumerateObject()
                .SelectMany(target => target.Value.EnumerateObject())
                .Where(library => Packs.Any(pack => library.Name.Contains(pack, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(FilesOf)
                .Select(file => Path.GetFileNameWithoutExtension(file))
        ];
    }

    private static IEnumerable<string> FilesOf(JsonProperty library) =>
        library.Value.TryGetProperty("runtime", out var files)
            ? files.EnumerateObject().Select(file => file.Name)
            : [];
}
