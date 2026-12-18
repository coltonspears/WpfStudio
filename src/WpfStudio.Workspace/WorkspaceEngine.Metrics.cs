using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Code > Code metrics…: one project's measurements, asked for only when the user presses Calculate. Nothing is kept between
/// requests and nothing runs on its own: the numbers are worked out from the current solution, open buffers included, and the
/// overlay keeps them until the user calculates again.
/// </summary>
public sealed partial class WorkspaceEngine
{
    public async Task<CodeMetricsResult> GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Code-behind names the elements its XAML declares; without the page projection those would be unknown types.
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return Refused("The language workspace is unavailable. Open a solution and try again.");
        var path = Path.GetFullPath(request.ProjectPath);
        // A project with several target frameworks is one set of files; the first is measured.
        var project = solution.Projects.FirstOrDefault(candidate => candidate.FilePath is { } file && string.Equals(Path.GetFullPath(file), path, StringComparison.OrdinalIgnoreCase));
        if (project is null) return Refused("The project is not part of the loaded solution. Reload the solution and try again.");
        var only = request.FilePath is null ? null : Path.GetFullPath(request.FilePath);
        return await CodeMetricCalculator.MeasureAsync(project, only, request.Generation, cancellationToken).ConfigureAwait(false);

        CodeMetricsResult Refused(string status) => new(request.Generation, false, request.ProjectPath, Path.GetFileNameWithoutExtension(request.ProjectPath), [], [], Status: status);
    }
}
