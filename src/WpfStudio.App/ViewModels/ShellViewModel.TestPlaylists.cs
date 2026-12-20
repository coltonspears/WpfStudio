using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.ViewModels;

/// <summary>Test playlists and repeated test runs from the Build menu, the command palette and agents.</summary>
public sealed partial class ShellViewModel : ITestPlaylistHost
{
    Task<string?> ITestPlaylistHost.PickPlaylistAsync(string? folder) => _files.OpenFileAsync("Open a test playlist", "Test playlists|*.playlist|All files|*.*", folder);

    /// <summary>Build › Run selected tests until they fail…: the tests selected in the Tests pane, or its playlist when none is selected.</summary>
    [RelayCommand]
    private Task RunTestsUntilFailureAsync() => RepeatTestsAsync(Tests.RunUntilFailureCommand);

    /// <summary>The flaky check of the tests selected in the Tests pane, or of its playlist when none is selected.</summary>
    [RelayCommand]
    private Task CheckForFlakyTestsAsync() => RepeatTestsAsync(Tests.CheckForFlakyTestsCommand);

    private Task RepeatTestsAsync(IAsyncRelayCommand<TestNode?> command)
    {
        // The pane shows the run, and says what to select when nothing is.
        ShowToolCommand.Execute(Workbenches.Tests);
        if (!command.CanExecute(Tests.Selected))
        {
            Status = "Wait for the current workspace operation to finish";
            return Task.CompletedTask;
        }
        return command.ExecuteAsync(Tests.Selected);
    }

    async Task<StudioTestRun> IAgentIdeShell.RunRepeatedTestsForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, bool saveDocuments,
        IProgress<StudioProgress> progress, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        if (IsBusy) throw new InvalidOperationException(BusyForAgent());
        DocumentSaving.Require(saveDocuments, "tests_run", UnsavedForAgent());
        var clock = Stopwatch.StartNew();
        // "Run 3 of 10" is the shell's status while the tests run.
        void Narrate(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Status) && ReferenceEquals(sender, this)) progress.Report(new(Status));
        }
        PropertyChanged += Narrate;
        (TestsViewModel.AgentRun Run, TestRepeatOutcome Repeat) result;
        try
        {
            result = await Tests.RunRepeatedForAgentAsync(choices, failedOnly, repeat, stopOnFailure, token);
        }
        finally
        {
            PropertyChanged -= Narrate;
        }
        token.ThrowIfCancellationRequested();
        var (run, repeated) = result;
        var buildErrors = run.Ran ? [] : BuildAndLaunch.BuildDiagnostics.Where(d => d.Severity.Equals("Error", StringComparison.OrdinalIgnoreCase)).ToArray();
        string status = run.Ran ? Status : buildErrors.Length > 0 ? "No test was run: the build failed." : $"No test was run: {Status}";
        var counts = repeated.Lines.Select(line => new StudioTestPassCount(line.ProjectPath, line.ClassName, line.Method, line.Case, line.Runs, line.Passed, line.Failed, line.Skipped,
            line.FirstFailure?.Message, line.FirstFailedRun)).ToArray();
        return new(run.Ran && !repeated.Cancelled, status, clock.Elapsed, run.Tests, buildErrors, run.Ran ? new(repeated.Requested, repeated.Runs, repeated.FailedRun, counts) : null);
    }
}
