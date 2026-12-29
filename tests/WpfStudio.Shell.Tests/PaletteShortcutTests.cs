using WpfStudio.App.Features.Workbench;

namespace WpfStudio.Shell.Tests;

public sealed class PaletteShortcutTests
{
    /// <summary>Two commands with one shortcut means that one of them never runs from the keyboard.</summary>
    [Fact]
    public async Task NoTwoCommandsShowTheSameShortcut()
    {
        await using var test = new ShellTestContext();
        var shared = ((ICommandPaletteHost)test.Shell).CommandEntries().Where(entry => entry.HasShortcut)
            .GroupBy(entry => entry.Shortcut, StringComparer.OrdinalIgnoreCase).Where(group => group.Select(entry => entry.Label).Distinct().Skip(1).Any())
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(entry => entry.Label))}").ToArray();
        Assert.Empty(shared);
    }
}
