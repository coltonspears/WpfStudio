using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Solution Explorer's file nesting as the shell keeps it: the mode is saved in file-nesting.json in the data folder
/// whenever it changes, read when the first tree is built rather than at startup, and chosen from the command palette.
/// </summary>
public sealed partial class ShellViewModel
{
    private FileNestingStore? _fileNestingStore;
    /// <summary>The save under way, which the next one waits for so that the last mode chosen is the one on disk.</summary>
    private Task _fileNestingSave = Task.CompletedTask;
    private FileNestingStore FileNestingStore => _fileNestingStore ??= new(_paths.DataDirectory);

    private void InitializeFileNesting()
    {
        Explorer.ReadSavedNesting = () => FileNestingStore.Read();
        Explorer.Post = _dispatcher.Post;
        Explorer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Explorer.TracksActiveFile)) Explorer.Track(CurrentEditor?.State.Path);
        };
        Explorer.NestingChanged += mode => (_fileNestingSave = SaveFileNestingAsync(_fileNestingSave, mode)).Forget(ReportBackgroundFault);
    }

    private async Task SaveFileNestingAsync(Task previous, FileNestingMode mode)
    {
        try { await previous; }
        catch (Exception exception) when (exception is not OperationCanceledException) { } // Reported when it failed.
        await FileNestingStore.SaveAsync(mode, _lifetime.Token);
    }

    /// <summary>Opens the command palette on the three ways Solution Explorer can nest files.</summary>
    [RelayCommand] private void ChooseFileNesting() => Palette.OpenCommands("> File nesting: ");

    /// <summary>Finds the active document's file in Solution Explorer, opening the file it nests under, and shows the explorer.</summary>
    [RelayCommand] private void ShowActiveDocumentInExplorer()
    {
        if (ActiveDocument?.State.Path is not { Length: > 0 } path) { Status = "Open a file to find it in Solution Explorer"; return; }
        if (!Explorer.Reveal(path)) { Status = $"{System.IO.Path.GetFileName(path)} is not in Solution Explorer"; return; }
        ToolRequested?.Invoke(Workbenches.Explorer);
    }

    /// <summary>Turns following the active editor on or off; turning it on goes to its file at once.</summary>
    [RelayCommand]
    private void ToggleFileTracking()
    {
        Explorer.TracksActiveFile = !Explorer.TracksActiveFile;
        Status = Explorer.TracksActiveFile ? "Solution Explorer follows the active file" : "Solution Explorer no longer follows the active file";
    }

    private IEnumerable<PaletteEntry> FileNestingCommands()
    {
        yield return Command("View", "Solution Explorer: show the active document", ShowActiveDocumentInExplorerCommand, icon: "Folder", detail: "Select its file in the tree, opening the folders and files above it");
        yield return Command("View", Explorer.TracksActiveFile ? "Solution Explorer: stop following the active file" : "Solution Explorer: follow the active file", ToggleFileTrackingCommand, icon: "Target",
            detail: "Select the file of the editor that comes to the front");
        yield return Command("View", Explorer.ShowsFolder ? "Solution Explorer: show the projects" : "Solution Explorer: show the folder on disk", Explorer.ToggleFolderViewCommand, icon: "Folder",
            detail: "The files that are in no project too, such as read-me files, build properties and workflows");
        yield return Command("View", "Solution Explorer: collapse all", Explorer.CollapseAllCommand, icon: "Collapse", detail: "Close every project and folder");
        yield return Command("View", "Solution Explorer: file nesting…", ChooseFileNestingCommand, icon: "Tree", detail: "Off, as Visual Studio does, or also partial-class files");
        foreach (var mode in FileNestingModes.All)
            yield return Command("View", "File nesting: " + FileNestingModes.Label(mode), Explorer.ChooseNestingCommand, mode, icon: "Tree",
                detail: (mode == Explorer.NestingMode ? "Current. " : "") + FileNestingModes.Description(mode));
    }
}
