using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Coverage;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.App.ViewModels;

/// <summary>Code coverage: the coverage view of the Tests pane, its margin in each editor, and the commands that start from the editor.</summary>
public sealed partial class ShellViewModel
{
    private CoverageViewModel? _coverage;

    /// <summary>Made when the Tests pane or a command first asks for it. Until a result is there, no editor is told anything.</summary>
    public CoverageViewModel Coverage => _coverage ??= CreateCoverage();

    private CoverageViewModel CreateCoverage()
    {
        var coverage = new CoverageViewModel(this, Tests, _files, Features.GitService, Messenger, _paths.DataDirectory);
        coverage.Changed += ShowCoverageInEditors;
        Documents.CollectionChanged += ShowCoverageInOpened;
        return coverage;
    }

    private void ShowCoverageInEditors()
    {
        if (_coverage is not { } coverage) return;
        foreach (var document in Documents) document.ShowCoverage(coverage.ForEditor(document.State.Path));
    }

    private void ShowCoverageInOpened(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_coverage is not { HasResult: true } coverage || e.NewItems is null) return;
        foreach (var document in e.NewItems.OfType<EditorViewModel>()) document.ShowCoverage(coverage.ForEditor(document.State.Path));
    }

    [RelayCommand]
    private Task RunTestAtCaretWithCoverageAsync()
    {
        if (ActiveDocument is { IsCSharp: true } document) return Coverage.RunAtAsync(document.State.Path, document.State.CaretLine);
        Status = "Open a C# file with tests first";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task NextUncoveredAsync() => UncoveredAsync(forward: true);

    [RelayCommand]
    private Task PreviousUncoveredAsync() => UncoveredAsync(forward: false);

    /// <summary>Moves the caret to the next stretch of code in this file that the last coverage run did not fully reach.</summary>
    private Task UncoveredAsync(bool forward)
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file first";
            return Task.CompletedTask;
        }
        if (document.Coverage is null)
        {
            Status = !Coverage.HasResult ? "Run tests with coverage first" : !Coverage.ShowInEditor ? "Coverage is hidden in the editor. Show it to go through it." : "The last coverage run did not measure this file";
            return Task.CompletedTask;
        }
        if (document.NextUncoveredLine(forward) is not { } line)
        {
            Status = forward ? "No code below the caret that did not run" : "No code above the caret that did not run";
            return Task.CompletedTask;
        }
        return GuardAsync(() => NavigateAsync(document.State.Path, line, 1));
    }

    [RelayCommand]
    private void ShowCoverage()
    {
        Coverage.IsOpen = true;
        ToolRequested?.Invoke(Workbenches.Tests);
    }

    private IEnumerable<PaletteEntry> CoverageCommands()
    {
        yield return Command("Tests", "Run all tests with coverage", Coverage.RunAllCommand, icon: "Gauge", detail: "Which lines the tests reach, in the Tests pane and beside the code");
        yield return Command("Tests", "Run test at caret with coverage", RunTestAtCaretWithCoverageCommand, icon: "Gauge", detail: "The test around the caret, or every test in the file");
        yield return Command("Tests", "Run failed tests with coverage", Coverage.RunFailedCommand, icon: "Gauge");
        yield return Command("Tests", "Show coverage", ShowCoverageCommand, icon: "Gauge", detail: "The last coverage run, by assembly, type and method");
        yield return Command("View", Coverage.ShowInEditor ? "Hide coverage in editor" : "Show coverage in editor", Coverage.ToggleEditorCommand, icon: "Eye", detail: "The bar beside each line the last coverage run measured");
        yield return Command("Tests", "Next uncovered code", NextUncoveredCommand, icon: "ArrowDown", shortcut: "Alt+Shift+PageDown", detail: "The next lines in this file that no test ran");
        yield return Command("Tests", "Previous uncovered code", PreviousUncoveredCommand, icon: "ArrowUp", shortcut: "Alt+Shift+PageUp");
        yield return Command("Tests", "Export coverage…", Coverage.ExportCommand, icon: "Export", detail: "As Cobertura XML for other tools, or as an HTML summary");
        yield return Command("Tests", "Clear coverage", Coverage.ClearCommand, icon: "Trash");
    }
}
