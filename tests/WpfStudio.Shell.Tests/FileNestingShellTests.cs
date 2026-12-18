using System.Diagnostics;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Shell.Tests;

/// <summary>File nesting as the shell offers it: the command palette's choice and the file that keeps it.</summary>
public sealed class FileNestingShellTests
{
    [Fact]
    public async Task ThePaletteCommandListsTheThreeModesAndTheOneChosenIsSaved()
    {
        await using var test = new ShellTestContext();
        Assert.Equal(FileNestingMode.WithPartialFiles, test.Shell.Explorer.NestingMode);

        test.Shell.Palette.OpenCommands("> Solution Explorer: file nesting");
        await test.Shell.Palette.Results.First(entry => entry.Label == "Solution Explorer: file nesting…").Execute();
        Assert.True(test.Shell.Palette.IsOpen);
        string[] modes = ["File nesting: Off", "File nesting: As Visual Studio does", "File nesting: Also partial-class files"];
        Assert.All(modes, label => Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == label && entry.Category == "View"));
        Assert.StartsWith("Current.", test.Shell.Palette.Results.First(entry => entry.Label == modes[2]).Detail, StringComparison.Ordinal);

        await test.Shell.Palette.Results.First(entry => entry.Label == modes[0]).Execute();
        Assert.Equal(FileNestingMode.Off, test.Shell.Explorer.NestingMode);
        Assert.False(test.Shell.Explorer.NestRelatedFiles);
        Assert.Equal(FileNestingModes.Status(FileNestingMode.Off), test.Shell.Status);

        // Saved in the background; a later session reads it when it builds its first tree.
        var store = new FileNestingStore(Path.Combine(test.Root, "state"));
        var clock = Stopwatch.StartNew();
        while (store.Read() != FileNestingMode.Off && clock.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(20);
        Assert.Equal(FileNestingMode.Off, store.Read());

        test.Shell.Palette.OpenCommands("> File nesting: ");
        Assert.StartsWith("Current.", test.Shell.Palette.Results.First(entry => entry.Label == modes[0]).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowingTheActiveDocumentWithNoFileOpenSaysWhatToDo()
    {
        await using var test = new ShellTestContext();
        test.Shell.Palette.OpenCommands("> Solution Explorer: show the active document");
        await test.Shell.Palette.Results.First(entry => entry.Label == "Solution Explorer: show the active document").Execute();
        Assert.Equal("Open a file to find it in Solution Explorer", test.Shell.Status);
    }
}
