using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// Collects what a custom tool complains about.
/// </summary>
/// <param name="tool">The tool's name.</param>
/// <param name="file">The file it works on.</param>
internal sealed class GeneratorMessages(string tool, string file) : IVsGeneratorProgress
{
    private readonly List<IdeProblem> _problems = [];

    /// <summary>
    /// The complaints.
    /// </summary>
    public IReadOnlyList<IdeProblem> Problems => _problems;

    /// <inheritdoc/>
    public int GeneratorError(int fWarning, uint dwLevel, string bstrError, uint dwLine, uint dwColumn)
    {
        _problems.Add(new IdeProblem(fWarning == 0 ? ProblemSeverity.Error : ProblemSeverity.Warning, bstrError)
        {
            Code = tool,
            File = file,
            Line = NumberOf(dwLine),
            Column = NumberOf(dwColumn)
        });

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Progress(uint nComplete, uint nTotal) => VSConstants.S_OK;

    /// <summary>
    /// Adds a complaint about the tool itself.
    /// </summary>
    /// <param name="text">What went wrong.</param>
    public void Add(string text) => _problems.Add(new IdeProblem(ProblemSeverity.Error, text) { Code = tool, File = file });

    // The tool counts from 0, and passes the largest number when it doesn't know the place.
    private static int NumberOf(uint position) => position >= int.MaxValue ? 0 : (int)position + 1;
}
