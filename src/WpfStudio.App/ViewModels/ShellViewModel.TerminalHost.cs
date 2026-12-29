using System.IO;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.ViewModels;

/// <summary>What the terminals ask of the shell, those of the Agents pane included.</summary>
public sealed partial class ShellViewModel : ITerminalHost
{
    // Opening one as text shows nothing, and running it is not what a click on a build's output means.
    private static readonly HashSet<string> NotText = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".pdb", ".lib", ".obj", ".winmd", ".nupkg", ".snupkg", ".zip", ".7z", ".gz", ".msi", ".msix", ".binlog", ".cache"
    };

    private Action? _terminalLookChanged;

    TerminalLook ITerminalHost.Look => new()
    {
        FontFamily = Editor.FontFamily,
        FontSize = Editor.FontSize,
        Colours = TerminalPalette.For(Theme.Palette)
    };

    event Action? ITerminalHost.LookChanged
    {
        add => _terminalLookChanged += value;
        remove => _terminalLookChanged -= value;
    }

    IClipboardService ITerminalHost.Clipboard => _clipboard;

    IReadOnlyList<string> ITerminalHost.LinkFolders => WorkspaceRoot is { Length: > 0 } root ? [root] : [];

    void ITerminalHost.OpenFile(string path, int line, int column)
    {
        if (Directory.Exists(path) || NotText.Contains(Path.GetExtension(path)))
        {
            _desktop.Reveal(path);
            return;
        }
        GuardAsync(() => NavigateAsync(path, line, column)).Forget(ReportBackgroundFault);
    }

    void ITerminalHost.Report(string message) => Status = message;

    void ITerminalHost.OpenPage(string address)
    {
        _desktop.OpenUrl(address);
        Status = "Opened " + address + " in the browser";
    }
}
