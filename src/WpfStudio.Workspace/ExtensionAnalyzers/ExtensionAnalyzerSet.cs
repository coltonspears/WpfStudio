using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace.ExtensionAnalyzers;

/// <summary>
/// The libraries with analyzers that extensions add to every project.
/// </summary>
/// <param name="paths">Their files.</param>
internal sealed class ExtensionAnalyzerSet(IEnumerable<string> paths)
{
    private readonly IReadOnlyList<ExtensionAnalyzerReference> _references =
    [
        .. paths
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .Select(path => new ExtensionAnalyzerReference(path))
    ];

    /// <summary>
    /// The solution with these analyzers in each C# project, and without those of another set. A project that has a library of the same
    /// name keeps its own, which the build uses too.
    /// </summary>
    /// <param name="solution">The solution.</param>
    public Solution AddTo(Solution solution)
    {
        foreach (var project in solution.Projects.Where(project => project.Language == LanguageNames.CSharp))
        {
            var own = project.AnalyzerReferences
                .Where(reference => reference is not ExtensionAnalyzerReference)
                .ToList();
            var names = own
                .Select(reference => Path.GetFileName(reference.FullPath))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = _references.Where(reference => !names.Contains(Path.GetFileName(reference.FullPath)));
            solution = solution.WithProjectAnalyzerReferences(project.Id, [.. own, .. added]);
        }

        return solution;
    }

    /// <summary>
    /// Whether these are the libraries.
    /// </summary>
    /// <param name="paths">Some libraries.</param>
    public bool Has(IReadOnlyCollection<string> paths) =>
        _references
            .Select(reference => reference.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(paths.Where(File.Exists));
}
