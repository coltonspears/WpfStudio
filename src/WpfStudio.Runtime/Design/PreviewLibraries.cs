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
    /// <param name="lacksLibraries">What the process says of itself, see <see cref="PreviewSnapshot"/>.</param>
    public static bool Suffice(string? assemblyPath, PreviewReferenceSet? earlier, PreviewReferenceSet? now, bool lacksLibraries) =>
        MissedNothing(assemblyPath, earlier, now, lacksLibraries) || AreSame(assemblyPath, earlier, now);

    /// <summary>Whether nothing the process was given is gone, and it has not looked for what is new.</summary>
    internal static bool MissedNothing(string? assemblyPath, PreviewReferenceSet? earlier, PreviewReferenceSet? now, bool lacksLibraries)
    {
        if (ReferenceEquals(earlier, now)) return true;
        if (lacksLibraries) return false;
        if (earlier is not null && (now is null || earlier.Assemblies.Except(now.Assemblies).Any()
            || earlier.SearchDirectories.Except(now.SearchDirectories, StringComparer.OrdinalIgnoreCase).Any())) return false;
        return !AddsSatellites(assemblyPath, earlier, now);
    }

    /// <summary>
    /// Whether there are resources in another language that neither the process nor the build has. The process cannot say that it
    /// missed those: .NET looks for them in every language it might show, and nearly always in vain.
    /// </summary>
    private static bool AddsSatellites(string? assemblyPath, PreviewReferenceSet? earlier, PreviewReferenceSet? now) =>
        now is not null && !string.IsNullOrWhiteSpace(assemblyPath) && Path.GetDirectoryName(assemblyPath) is { } output
            && now.Assemblies.Where(reference => reference.RelativePath.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase))
                .Except(earlier?.Assemblies ?? []).Any(reference => !File.Exists(Path.Combine(output, reference.RelativePath)));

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
