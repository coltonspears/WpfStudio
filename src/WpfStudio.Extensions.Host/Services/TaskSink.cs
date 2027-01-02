using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide.Problems;
using Task = Microsoft.VisualStudio.Shell.Task;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Shows the error lists of extensions in the Problems pane.
/// </summary>
/// <param name="problems">The pane.</param>
internal sealed class TaskSink(IIdeProblems problems) : ITaskSink
{
    /// <inheritdoc/>
    public void Changed(TaskProvider provider) => OnUiThread(() => problems.Set(SourceOf(provider),
    [
        .. provider.Tasks
            .OfType<Task>()
            .Where(task => task is ErrorTask || task.Category is TaskCategory.BuildCompile or TaskCategory.CodeSense)
            .Select(Of)
    ]));

    /// <inheritdoc/>
    public void Removed(TaskProvider provider) => OnUiThread(() => problems.Set(SourceOf(provider), []));

    /// <inheritdoc/>
    public void Show() => OnUiThread(problems.Show);

    /// <inheritdoc/>
    public void Open(Task task) => OnUiThread(() => _ = problems.GoToAsync(Of(task)));

    private static void OnUiThread(Action action) => ThreadHelper.JoinableTaskFactory.Run(async () =>
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        action();
    });

    private static string SourceOf(TaskProvider provider) => $"{provider.ProviderName}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(provider)}";

    // An extension counts lines and columns from 0.
    private static IdeProblem Of(Task task) => new(SeverityOf(task), task.Text)
    {
        File = string.IsNullOrEmpty(task.Document) ? null : task.Document,
        Line = task.Line + 1,
        Column = task.Column + 1
    };

    private static ProblemSeverity SeverityOf(Task task) => (task as ErrorTask)?.ErrorCategory switch
    {
        TaskErrorCategory.Error   => ProblemSeverity.Error,
        TaskErrorCategory.Warning => ProblemSeverity.Warning,
        _                         => ProblemSeverity.Message
    };
}
