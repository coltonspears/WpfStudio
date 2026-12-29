using System.Xml.Linq;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Keymap;

namespace WpfStudio.Shell.Tests;

/// <summary>Two commands with one shortcut means that one of them never runs from the keyboard.</summary>
public sealed class PaletteShortcutTests
{
    [Fact]
    public async Task NoTwoCommandsShowTheSameShortcut()
    {
        await using var test = new ShellTestContext();
        // Compared as keys: Shift+Alt+PgDn and Alt+Shift+PageDown are one shortcut.
        var shared = ((ICommandPaletteHost)test.Shell).CommandEntries()
            .Where(entry => entry.HasShortcut)
            .GroupBy(entry => Shortcut.Parse(entry.Shortcut)?.ToString() ?? entry.Shortcut, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(entry => entry.Label).Distinct().Skip(1).Any())
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(entry => entry.Label))}")
            .ToArray();
        Assert.Empty(shared);
    }

    [Fact]
    public void NoTwoCommandsOfTheWindowHaveTheSameKeys()
    {
        var bindings = XDocument.Load(Path.Combine(Root(), "src", "WpfStudio.App", "MainWindow.xaml"))
            .Root!.Elements()
            .Single(element => element.Name.LocalName == "Window.InputBindings")
            .Elements()
            .Select(element => (
                Keys: string.Join('+', ((string?)element.Attribute("Modifiers") ?? "").Split('+').Order(StringComparer.Ordinal)) + " " + (string?)element.Attribute("Key"),
                Command: (string?)element.Attribute("Command") + (string?)element.Attribute("CommandParameter")))
            .ToArray();

        Assert.True(bindings.Length > 50, $"Only {bindings.Length} key bindings were read.");
        Assert.Empty(bindings.GroupBy(binding => binding.Keys).Where(group => group.Skip(1).Any()).Select(group => $"{group.Key}: {string.Join(", ", group.Select(binding => binding.Command))}"));
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "WpfStudio.sln")))
            directory = directory.Parent ?? throw new DirectoryNotFoundException();
        return directory.FullName;
    }
}
