using System.Collections.Concurrent;
using WpfStudio.Contracts;
using WpfStudio.Core.Resx;

namespace WpfStudio.Workspace;

/// <summary>
/// Keeps what MSBuild said about each project's references, so that opening another view of a project does not run MSBuild again. An
/// answer is used again only while the files it came from are as they were; where that cannot be told, MSBuild is asked.
/// </summary>
internal sealed class PreviewReferenceCache
{
    internal sealed record Question(string Project, string Configuration, string? Framework);

    /// <param name="Stamp">The state of the files the answer came from; null when it is not to be used again without asking.</param>
    private sealed record Answer(PreviewReferenceResolver.Resolution Resolution, string? Stamp);

    // Files MSBuild and NuGet find by name in the folders above a project, besides those the project fingerprint follows.
    private static readonly string[] FoundByName = ["global.json", "NuGet.Config"];

    private readonly ConcurrentDictionary<Question, Answer> _answers = new(Comparer.Instance);

    /// <summary>The last answer, whether or not it still holds. Something to draw with until <see cref="ResolveAsync"/> has said so.</summary>
    public PreviewReferenceSet? Last(Question question) => _answers.TryGetValue(question, out var answer) ? answer.Resolution.References : null;

    /// <param name="ask">Asks MSBuild.</param>
    /// <param name="again">Asks it even when no file it read seems to have changed.</param>
    public async Task<PreviewReferenceSet> ResolveAsync(Question question, Func<Question, CancellationToken, Task<PreviewReferenceResolver.Resolution>> ask, bool again, CancellationToken cancellationToken)
    {
        if (!again && _answers.TryGetValue(question, out var known) && known.Stamp is { } stamp
            && await Task.Run(() => StampOf(known.Resolution, unchangedSince: null, cancellationToken), cancellationToken).ConfigureAwait(false) == stamp)
            return known.Resolution.References;
        var started = DateTime.UtcNow;
        var resolution = await ask(question, cancellationToken).ConfigureAwait(false);
        // A project that could not be resolved may be the next time, and not for a reason its files show.
        var taken = resolution.References.Warnings.Count > 0 ? null
            : await Task.Run(() => StampOf(resolution, started, cancellationToken), cancellationToken).ConfigureAwait(false);
        _answers[question] = new(resolution, taken);
        return resolution.References;
    }

    /// <param name="unchangedSince">When MSBuild was asked, for an answer just given: a file written since then may have come too late for it.</param>
    private static string? StampOf(PreviewReferenceResolver.Resolution resolution, DateTime? unchangedSince, CancellationToken cancellationToken)
    {
        if (ProjectFingerprint.Compute(resolution.Projects, [], solutionDirectory: null, unchangedSince, cancellationToken) is not { } projects) return null;
        var files = new HashSet<string>(resolution.Inputs, StringComparer.OrdinalIgnoreCase);
        // A library that was rebuilt can need others than it did.
        files.UnionWith(resolution.References.Assemblies.Select(reference => reference.Path));
        foreach (var project in resolution.Projects)
            for (var directory = Path.GetDirectoryName(project); directory is not null; directory = Path.GetDirectoryName(directory))
                foreach (var name in FoundByName) files.Add(Path.Combine(directory, name));
        var lines = new List<string> { projects };
        try
        {
            foreach (var path in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = new FileInfo(path);
                if (file.Exists && file.LastWriteTimeUtc >= unchangedSince) return null;
                lines.Add(file.Exists ? $"{path}|{file.LastWriteTimeUtc.Ticks}|{file.Length}" : path + "|none");
            }
            // The libraries of a reference are looked for beside it, and its resources in other languages in the folders there.
            foreach (var directory in resolution.References.SearchDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lines.AddRange(Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.OrdinalIgnoreCase));
                foreach (var folder in Directory.EnumerateDirectories(directory).Order(StringComparer.OrdinalIgnoreCase))
                    if (ResxCultures.IsCulture(Path.GetFileName(folder)))
                        lines.AddRange(Directory.EnumerateFiles(folder, "*.resources.dll").Order(StringComparer.OrdinalIgnoreCase));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return string.Join('\n', lines);
    }

    private sealed class Comparer : IEqualityComparer<Question>
    {
        public static readonly Comparer Instance = new();

        public bool Equals(Question? x, Question? y) => ReferenceEquals(x, y) || x is not null && y is not null && x.Framework == y.Framework
            && string.Equals(x.Project, y.Project, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Configuration, y.Configuration, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(Question question) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(question.Project),
            StringComparer.OrdinalIgnoreCase.GetHashCode(question.Configuration), question.Framework);
    }
}
