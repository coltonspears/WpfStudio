using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Output;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as the Tests pane sees it, and the test commands that start from the editor.</summary>
public sealed partial class ShellViewModel : ITestHost
{
    public TestsViewModel Tests { get; }

    Task ITestHost.RunTestsAsync(Func<CancellationToken, Task<IReadOnlyList<string>>> targets, Func<string, CancellationToken, Task<string>> run, CancellationToken cancel, string? configuration) =>
        BuildAndLaunch.RunTestsAsync(targets, run, cancel, configuration);
    IReadOnlyList<string> ITestHost.Configurations => Configurations;
    string ITestHost.DataDirectory => _paths.DataDirectory;
    Task<string?> ITestHost.PickRunSettingsAsync(string? folder) => _files.OpenFileAsync("Choose a test settings file", "Test settings|*.runsettings|All files|*.*", folder);
    async Task<bool> ITestHost.PrepareDebuggerAsync()
    {
        if (Debugger.IsActive) { Status = "The debugger is already running"; return false; }
        return await BuildAndLaunch.EnsureDebuggerAsync();
    }
    Task ITestHost.AttachDebuggerAsync(int processId, CancellationToken cancel) => Debugger.AttachToAsync(processId, cancel);
    void ITestHost.AppendOutput(string text) => AppendOutput(text, OutputSources.Tests);
    async Task ITestHost.SyncEditorsAsync(CancellationToken cancel) { foreach (var document in Documents.Where(document => document.IsCSharp).ToArray()) await document.SyncAsync(cancel); }
    async Task ITestHost.OpenFrameAsync(StackFrameText frame)
    {
        if ((InWorkspace(frame) ?? await DeclarationAsync(frame)) is { } place) await NavigateAsync(place.Path, place.Line, place.Column);
        else Status = $"{frame.Type}.{frame.Method} is not in this solution";
    }
    void ITestHost.TestResultsChanged() { foreach (var document in Documents) document.RefreshTestOutcomes(); }

    TestOutcome IDocumentSessionHost.OutcomeOfTest(CodeLensEntry entry) => entry.Test is { } test ? Tests.OutcomeOf(test.ClassName, test.Method) : TestOutcome.NotRun;
    Task IDocumentSessionHost.RunTestOfLensAsync(CodeLensEntry entry, bool debug) => entry.Test is { } test ? Tests.RunDeclaredAsync(test.ClassName, test.Method, debug) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanRunWorkspaceOperation))] private Task RunTestAtCaretAsync() => TestAtCaretAsync(debug: false);
    [RelayCommand(CanExecute = nameof(CanRunWorkspaceOperation))] private Task DebugTestAtCaretAsync() => TestAtCaretAsync(debug: true);
    private Task TestAtCaretAsync(bool debug)
    {
        if (ActiveDocument is { IsCSharp: true } document) return Tests.RunAtAsync(document.State.Path, document.State.CaretLine, debug);
        Status = "Open a C# file with tests first";
        return Task.CompletedTask;
    }

    private IEnumerable<PaletteEntry> TestCommands()
    {
        yield return Command("Tests", "Run all tests", TestCommand, icon: "Flask");
        yield return Command("Tests", "Run test at caret", RunTestAtCaretCommand, icon: "Play", shortcut: "Ctrl+Shift+T", detail: "The test around the caret, or every test in the file");
        yield return Command("Tests", "Debug test at caret", DebugTestAtCaretCommand, icon: "Bug", detail: "Breakpoints in the test and in what it calls are hit");
        yield return Command("Tests", "Go to test or tested type", GoToTestCommand, icon: "Target", detail: "From a class to its tests and back; a class without tests can have one made");
        yield return Command("Tests", "Run failed tests", Tests.RunFailedCommand, icon: "Error", detail: "The ones that failed when they last ran");
        yield return Command("Tests", "Run the same tests again", Tests.RunAgainCommand, icon: "Restart");
        yield return Command("Tests", "Test run setup…", Tests.ShowRunSetupCommand, icon: "Settings", detail: "A settings file, environment variables, a configuration, a framework and arguments for every test run");
        yield return Command("View", "Tests", ShowToolCommand, Workbenches.Tests, icon: "Flask", detail: "Every test of the solution and what it did when it last ran");
    }
}
