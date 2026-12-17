using CommunityToolkit.Mvvm.Input;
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

    private IEnumerable<PaletteEntry> FileNestingCommands()
    {
        yield return Command("View", "Solution Explorer: file nesting…", ChooseFileNestingCommand, icon: "Tree", detail: "Off, as Visual Studio does, or also partial-class files");
        foreach (var mode in FileNestingModes.All)
            yield return Command("View", "File nesting: " + FileNestingModes.Label(mode), Explorer.ChooseNestingCommand, mode, icon: "Tree",
                detail: (mode == Explorer.NestingMode ? "Current. " : "") + FileNestingModes.Description(mode));
    }
}
