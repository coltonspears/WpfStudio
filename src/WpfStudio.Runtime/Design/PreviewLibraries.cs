using System.IO;
using WpfStudio.Contracts;
using WpfStudio.PreviewDependencies;

namespace WpfStudio.Runtime.Design;

/// <summary>What a project's references add to its build.</summary>
public static class PreviewLibraries
{
    /// <summary>
    /// Whether a view drawn by a process that was given <paramref name="earlier"/> would look the same from one given
    /// <paramref name="now"/>: the process missed nothing, or the later references name no library the build and the earlier ones lack.
    /// </summary>
    public static bool Suffice(string? assemblyPath, PreviewReferenceSet? earlier, PreviewReferenceSet? now, bool lacksLibraries) =>
        PreviewReferenceSet.Suffices(earlier, now, lacksLibraries) || AreSame(assemblyPath, earlier, now);

    private static bool AreSame(string? assemblyPath, PreviewReferenceSet? first, PreviewReferenceSet? second)
    {
        // Without a build nothing of the project is loaded, and so nothing it references.
        if (string.IsNullOrWhiteSpace(assemblyPath) || Path.GetDirectoryName(assemblyPath) is not { } output || !File.Exists(assemblyPath)) return true;
        return Added(first).SequenceEqual(Added(second));

        // The build's own copy of a library is the one that loads, so one it has is not counted.
        IEnumerable<PreviewReference> Added(PreviewReferenceSet? references) => (references?.Assemblies ?? [])
            .Concat(PreviewDependencyCatalog.SearchDirectories(references).SelectMany(PreviewDependencyCatalog.Libraries).Select(file => new PreviewReference(file, Path.GetFileName(file))))
            .Where(reference => !File.Exists(Path.Combine(output, reference.RelativePath)));
    }
}
