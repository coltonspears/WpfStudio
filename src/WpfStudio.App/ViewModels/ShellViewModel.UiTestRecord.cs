using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Features.UiTestRecord;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Core.Wpf;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Build › Record UI test… as the shell serves it: the overlay, built the first time it opens or an agent records; the inspected app's
/// session and Pick from app, from live inspection; the solution's test projects; and the XAML and file changes, through the editor.
/// </summary>
public sealed partial class ShellViewModel : IUiTestRecordHost, IUiTestRecordAgentShell
{
    // A project's C# files are searched for a type of the test's name; this bounds that search.
    private const int MaximumScannedTestFiles = 4000, MaximumTestProjects = 500;

    /// <summary>The Record UI test overlay; null until it is first opened or an agent records.</summary>
    public UiTestRecordViewModel? UiTestRecord { get; private set; }

    /// <summary>Build › Record UI test…</summary>
    [RelayCommand]
    private Task OpenUiTestRecordAsync() => GuardAsync(() => UiTestRecordModel().OpenAsync());

    private UiTestRecordViewModel UiTestRecordModel()
    {
        if (UiTestRecord is { } existing) return existing;
        var model = UiTestRecord = new(this, _dispatcher, new WorkspaceStateStore<UiTestRecordSavedState>("uitest-record", _paths.DataDirectory));
        OnPropertyChanged(nameof(UiTestRecord));
        LiveInspection.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(InspectionViewModel.IsConnected) or nameof(InspectionViewModel.IsPaused)) model.ConnectionChanged();
        };
        // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && model.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        return model;
    }

    // ------------------------------------------------------------------ IUiTestRecordHost

    IInspectionSession? IUiTestRecordHost.UiTestSession => LiveInspection.UiTestRecordSession;
    string? IUiTestRecordHost.UiTestWorkspacePath => Workspace?.Path;
    CancellationToken IUiTestRecordHost.UiTestLifetime => _lifetime.Token;
    void IUiTestRecordHost.ShowUiTestStatus(string status) => Status = status;
    void IUiTestRecordHost.ReportUiTestFault(Exception fault) => ReportBackgroundFault(fault);

    void IUiTestRecordHost.UiTestRecordOpenChanged(bool isOpen)
    {
        UpdateDesignerOverlay();
        if (isOpen) Designer.IsOverlayOpen = true;
    }

    UiTestRecordApp? IUiTestRecordHost.UiTestApp()
    {
        var project = StartupProject is { IsExecutable: true } startup ? startup : Projects.FirstOrDefault(candidate => candidate.IsExecutable);
        return project is not null && UiTestRecordTestProjects.AppPath(project) is { } path ? new(path, project.AssemblyName ?? project.Name) : null;
    }

    async Task<IReadOnlyList<UiTestRecordTestProject>> IUiTestRecordHost.UiTestProjectsAsync(CancellationToken token)
    {
        var found = new List<UiTestRecordTestProject>();
        foreach (var project in Projects.Take(MaximumTestProjects).ToArray())
        {
            string? text = _store.Find(project.ProjectPath)?.Content;
            if (text is null)
            {
                try
                {
                    text = await File.ReadAllTextAsync(project.ProjectPath, token);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
            if (UiTestRecordTestProjects.Describe(project, text) is { } test) found.Add(test);
        }
        return [.. found.OrderBy(project => project.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    Task IUiTestRecordHost.StartUiTestAppAsync() => ExecuteWhenAvailableAsync(RunWithInspectionCommand);

    Task<UiTestRecordPick> IUiTestRecordHost.PickUiTestElementAsync(CancellationToken token) => LiveInspection.PickForUiTestAsync(token);

    async Task<UiTestRecordOutcome> IUiTestRecordHost.AddUiTestAutomationIdAsync(UiTestRecordStep step, string automationId, CancellationToken token)
    {
        if (step.Source is not { } hint || step.ElementType is not { Length: > 0 } type)
            return new(false, "WPF did not say where this element is written in XAML, so WpfStudio cannot give it an AutomationId.");
        if (IsPreviewOpen) return new(false, "Finish the open change review first, then add the AutomationId.");
        if (LiveInspection.UiTestRecordSession is not { } session)
            return new(false, "Run the app with inspection again: WpfStudio checks the XAML against the running build before it changes it.");
        if (session.IsDebuggerPaused) return new(false, "The app is stopped in the debugger. Continue it, then add the AutomationId.");
        var modules = await session.GetModulesAsync(token);
        bool Current() => ReferenceEquals(LiveInspection.UiTestRecordSession, session);
        var verification = await InspectionSources.VerifyAsync(hint, modules, Current,
            (path, text) => XamlRuntimeSourceLocator.Locate(path, text, hint.Line, hint.Column, type, null), token);
        if (verification.Source is not { } source) return new(false, verification.Status);
        string file;
        using (source)
        {
            if (source.Location.Element is not { } element) return new(false, source.Location.Status);
            file = Path.GetFileName(source.Document.Path);
            var edit = UiTestRecordAutomationId.Create(source.Document.Path, source.Text, source.Document.Version, element, source.Module.AssemblyName, automationId);
            if (!edit.Success || edit.Edit is null) return new(false, edit.Error ?? edit.Explanation);
            var changes = await _edits.PrepareAsync(new WorkspaceEditResult([edit.Edit], []), token);
            if (!source.IsCurrent()) return new(false, "The XAML changed while the AutomationId was prepared. Add it again.");
            await _verifiedEdits.ApplyAsync(changes, source.IsCurrent, token);
        }
        return new(true, $"AutomationId {automationId} is written in {file} in the editor, and the steps on that element now use it. Save the file and run the app "
            + "with inspection again before you replay the test; Undo workspace edit takes the change back.");
    }

    async Task<string?> IUiTestRecordHost.UiTestClassProblemAsync(UiTestRecordTestProject project, string className, string file, CancellationToken token)
    {
        var paths = Projects.Where(candidate => string.Equals(candidate.ProjectPath, project.ProjectPath, StringComparison.OrdinalIgnoreCase))
            .SelectMany(candidate => candidate.Files).Select(source => source.Path).Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumScannedTestFiles).ToArray();
        if (_store.Find(file) is not null) return $"{Path.GetFileName(file)} is open in the editor already. Choose another class name: the recorder only writes new files.";
        // Open buffers stand for their files; the rest are read from disk off the UI thread.
        var open = paths.Select(path => (Path: path, Text: _store.Find(path)?.Content)).Where(entry => entry.Text is not null).ToDictionary(entry => entry.Path, entry => entry.Text!, StringComparer.OrdinalIgnoreCase);
        return await Task.Run(() => UiTestRecordTestProjects.ClassProblem(className, file, paths.Select(path => (path, Read(path)))), token);

        string Read(string path)
        {
            token.ThrowIfCancellationRequested();
            if (open.TryGetValue(path, out var text)) return text;
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return "";
            }
        }
    }

    async Task<UiTestRecordOutcome> IUiTestRecordHost.CreateUiTestFileAsync(string path, string text)
    {
        if (IsPreviewOpen) return new(false, "Finish the open change review first, then generate the test.");
        if (_store.Find(path) is not null || File.Exists(path))
            return new(false, $"{Path.GetFileName(path)} already exists. Choose another class name: the recorder only writes new files.");
        var edit = new WorkspaceEditResult([new DocumentEdits(path, 0, [new TextEdit(0, 0, text)], null, Create: true)], []);
        if (!await ReviewAndApplyAsync("Create the recorded UI test", edit)) return new(false, "Nothing was created.");
        return new(true, $"{Path.GetFileName(path)} is open in the editor. Save it to keep it, then build and run the test project.");
    }

    async Task IUiTestRecordHost.OpenUiTestPackageAsync(string projectPath, string package)
    {
        await OpenProjectPackagesAsync(projectPath);
        Features.Packages.Query = package;
        if (Features.Packages.SearchCommand.CanExecute(null)) await Features.Packages.SearchCommand.ExecuteAsync(null);
        Status = $"NuGet searches for {package}. Install it into the test project, then build the test.";
    }

    // ------------------------------------------------------------------ IUiTestRecordAgentShell

    Task<string> IUiTestRecordAgentShell.StartUiTestRecordingForAgentAsync(bool clear, CancellationToken token) => UiTestRecordModel().StartRecordingAsync(clear);

    async Task<UiTestRecordSnapshot> IUiTestRecordAgentShell.StopUiTestRecordingForAgentAsync(CancellationToken token)
    {
        var model = UiTestRecordModel();
        var snapshot = await model.SnapshotAsync();
        if (!snapshot.IsRecording && snapshot.Steps.Count == 0)
            throw new InvalidOperationException("Nothing is being recorded, and nothing was. Start with uitest_record_start, use the app, then stop.");
        return await model.StopRecordingAsync();
    }

    Task<UiTestRecordSnapshot> IUiTestRecordAgentShell.UiTestStepsForAgentAsync(CancellationToken token) => UiTestRecordModel().SnapshotAsync();

    Task<UiTestRecordGenerateContext> IUiTestRecordAgentShell.UiTestGenerateContextForAgentAsync(string? testProject, CancellationToken token) =>
        UiTestRecordModel().GenerateContextAsync(testProject);
}
