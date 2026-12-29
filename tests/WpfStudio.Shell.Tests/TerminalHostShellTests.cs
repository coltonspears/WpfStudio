using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Shell.Tests;

/// <summary>What the terminals ask of the shell.</summary>
public sealed class TerminalHostShellTests
{
    [Fact]
    public async Task LinksOpenInTheEditorInFileExplorerOrInTheBrowser()
    {
        await using var test = new ShellTestContext();
        ITerminalHost host = test.Shell;
        var source = await test.CreateFileAsync("Order.cs", "class Order\n{\n    int count;\n}\n");
        var program = await test.CreateFileAsync("Shop.dll", "MZ");

        host.OpenFile(source, 3, 9);
        await UntilAsync(() => test.Shell.ActiveDocument?.State.CaretOffset == "class Order\n{\n    int ".Length);
        Assert.Equal(source, test.Shell.ActiveDocument!.State.Path);

        // What cannot be read as text is shown where it is, and never run.
        host.OpenFile(program, 1, 1);
        host.OpenFile(test.Root, 1, 1);
        Assert.Equal([program, test.Root], test.Desktop.Revealed);
        Assert.Single(test.Shell.Documents);

        host.OpenPage("https://example.com/");
        Assert.Equal(["https://example.com/"], test.Desktop.Opened);
    }

    [Fact]
    public async Task TheLookFollowsTheThemeAndTheEditorsFont()
    {
        await using var test = new ShellTestContext();
        ITerminalHost host = test.Shell;
        var changes = 0;
        host.LookChanged += () => changes++;
        Assert.Equal("#18191D", host.Look.Colours.Background);
        test.Shell.SetThemeCommand.Execute("Light");
        // The service sends it, which is another one here.
        test.Shell.Messenger.Send(new ThemeChangedMessage(test.Shell.Theme.Palette));
        Assert.Equal("#F6F7F9", host.Look.Colours.Background);
        Assert.Equal(1, changes);
        test.Shell.Editor.FontFamily = "Consolas";
        test.Shell.Editor.FontSize = 16;
        test.Shell.Editor.ShowLineNumbers = false;
        Assert.Equal(("Consolas", 16d), (host.Look.FontFamily, host.Look.FontSize));
        Assert.Equal(3, changes);
    }
}
