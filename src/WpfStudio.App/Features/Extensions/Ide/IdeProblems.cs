using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The Problems pane, for extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="problems">What extensions found.</param>
/// <param name="messenger">Brings the pane to the front.</param>
public sealed class IdeProblems(ShellViewModel shell, ExtensionProblems problems, IMessenger messenger) : IIdeProblems
{
    /// <inheritdoc/>
    public IReadOnlyList<IdeProblem> All => [.. shell.Diagnostics.Select(Of)];

    /// <inheritdoc/>
    public void Set(string source, IReadOnlyList<IdeProblem> found) => problems.Set(source, [.. found.Select(Of)]);

    /// <inheritdoc/>
    public void Show() => messenger.Send(new ShowToolMessage(Workbenches.Problems));

    /// <inheritdoc/>
    public Task GoToAsync(IdeProblem problem) => shell.NavigateDiagnosticCommand.ExecuteAsync(Of(problem));

    private static WorkspaceDiagnostic Of(IdeProblem problem) => new(
        problem.Code,
        problem.Text,
        problem.Severity switch
        {
            ProblemSeverity.Error   => "Error",
            ProblemSeverity.Warning => "Warning",
            _                       => "Info"
        },
        problem.File,
        Math.Max(1, problem.Line),
        Math.Max(1, problem.Column),
        problem.Start,
        problem.Length,
        ProjectName: problem.Project,
        HelpLink: problem.HelpLink);

    private static IdeProblem Of(WorkspaceDiagnostic diagnostic) => new(
        diagnostic.Severity switch
        {
            "Error"   => ProblemSeverity.Error,
            "Warning" => ProblemSeverity.Warning,
            _         => ProblemSeverity.Message
        },
        diagnostic.Message)
    {
        Code = diagnostic.Id,
        File = diagnostic.Path,
        Line = diagnostic.Line,
        Column = diagnostic.Column,
        Start = diagnostic.Start,
        Length = diagnostic.Length,
        Project = diagnostic.ProjectName,
        HelpLink = diagnostic.HelpLink
    };
}
