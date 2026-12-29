using WpfStudio.App.Features.Output;
using WpfStudio.App.Features.Scratchpad;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the host of C# scratchpads (Tools &gt; C# scratchpad): their files open as ordinary editor tabs, their output goes
/// to the Output pane, and the project they can reference is the one Build project builds.
/// </summary>
public sealed partial class ShellViewModel : IScratchpadHost
{
    /// <summary>Created when the window first binds to it; it reads nothing from disk until a command runs.</summary>
    public ScratchpadViewModel Scratchpad => field ??= CreateScratchpad();

    private ScratchpadViewModel CreateScratchpad()
    {
        var scratchpad = new ScratchpadViewModel(this);
        // Run, Reference the current project and Add package follow the active tab.
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ActiveDocument)) scratchpad.ActiveDocumentChanged(); };
        // The designer's native preview would cover the overlay; while it is open the flag is held whatever the others decide.
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && scratchpad.IsOverlayOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        // Closing the window ends a run that is still going, with the programs it started.
        _lifetime.Token.Register(scratchpad.Dispose);
        return scratchpad;
    }

    string IScratchpadHost.DataDirectory => _paths.DataDirectory;
    IUiDispatcher IScratchpadHost.Dispatcher => _dispatcher;
    EditorViewModel? IScratchpadHost.CurrentEditor => CurrentEditor;
    WorkspaceProject? IScratchpadHost.CurrentProject => CurrentProject;
    Task IScratchpadHost.OpenDocumentAsync(string path) { RecordNavigationOrigin(); return OpenDocumentAsync(path); }
    Task<bool> IScratchpadHost.SaveDocumentAsync(EditorViewModel editor) => SaveDocumentAsync(editor);
    Task IScratchpadHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    Task<bool> IScratchpadHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    void IScratchpadHost.AppendOutput(string text) => AppendOutput(text, OutputSources.Scratchpad);
    void IScratchpadHost.ShowOutput() => ToolRequested?.Invoke(Workbenches.Output);
    void IScratchpadHost.ShowStatus(string status) => Status = status;

    async Task IScratchpadHost.CloseDocumentAsync(string path)
    {
        foreach (var document in Documents.Where(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray())
            await DocumentSessions.CloseDocumentAsync(document, discardChanges: true);
    }

    Task IScratchpadHost.FollowRenameAsync(string from, string to) => ((ISolutionExplorerFileHost)this).FollowMovesAsync([new FileMove(from, to, false)]);

    void IScratchpadHost.OverlayChanged()
    {
        UpdateDesignerOverlay();
        if (Scratchpad.IsOverlayOpen) Designer.IsOverlayOpen = true;
    }

    private IEnumerable<PaletteEntry> ScratchpadCommands()
    {
        var scratchpad = Scratchpad;
        yield return Command("Tools", "New C# scratchpad", scratchpad.NewCommand, icon: "NewFile", detail: "A C# file run with dotnet run, with real NuGet packages and your projects");
        yield return Command("Tools", "Open C# scratchpad…", scratchpad.OpenListCommand, icon: "FolderOpen", detail: "Your scratchpads, the latest first: open, rename or delete");
        yield return Command("Tools", "Run scratchpad", scratchpad.RunCommand, shortcut: "Ctrl+Alt+F5", icon: "Play", detail: "Save and run the scratchpad in the active tab; the output goes to the Output pane");
        yield return Command("Tools", "Stop scratchpad", scratchpad.StopCommand, icon: "Stop", detail: "End the scratchpad's run and every process it started");
        yield return Command("Tools", "Scratchpad: reference the current project", scratchpad.ReferenceProjectCommand, icon: "Link",
            detail: CurrentProject is { } project ? "Add or remove #:project for " + project.Name : "Add or remove #:project for the project Build project builds");
        yield return Command("Tools", "Scratchpad: add package…", scratchpad.AddPackageCommand, icon: "Package", detail: "Add #:package with a version from your package sources");
    }
}
