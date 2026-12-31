using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using WpfStudio.Contracts;

namespace WpfStudio.App.Services;

public sealed class UiDispatcher(Dispatcher dispatcher) : IUiDispatcher
{
    public void Post(Action action) => _ = dispatcher.BeginInvoke(action);
    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default) => dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "This class owns shell navigation (C8).")]
public sealed class DesktopService : IDesktopService
{
    public void Reveal(string path)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
        if (File.Exists(path)) { start.ArgumentList.Add("/select,"); start.ArgumentList.Add(path); }
        else start.ArgumentList.Add(path);
        Process.Start(start);
    }
    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) throw new InvalidOperationException("Only web addresses can be opened.");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "Starts the official .NET installers through the shell, so they can ask Windows for elevation (C8).")]
public sealed class ShellInstallerLauncher : WpfStudio.Workspace.Runtimes.IInstallerLauncher
{
    public async Task<int> RunAsync(string path, CancellationToken cancellationToken)
    {
        // Passive shows the installer's progress without asking anything; the elevation prompt is the installer's own.
        using var process = Process.Start(new ProcessStartInfo(path, "/install /passive /norestart") { UseShellExecute = true })
            ?? throw new InvalidOperationException("The installer did not start.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "This class owns the clipboard and its contention handling (C8).")]
public sealed class ClipboardService : IClipboardService
{
    /// <summary>For views, which XAML creates out of the container's reach. It holds no state; view models take <see cref="IClipboardService"/>.</summary>
    public static ClipboardService Shared { get; } = new();
    public bool TrySetText(string text)
    {
        // Another application can hold the clipboard open at any moment.
        try { Clipboard.SetText(text); return true; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return false; }
    }
    public string? TryGetText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return null; }
    }
    public bool TrySetFiles(IReadOnlyList<string> paths)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths.ToArray());
        // Tells File Explorer to copy when these are pasted there, never to move them out from under the project.
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
        try
        {
            Clipboard.SetDataObject(data, copy: true);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return false; }
    }
    public IReadOnlyList<string> TryGetFiles()
    {
        try { return Clipboard.ContainsFileDropList() ? [.. Clipboard.GetFileDropList().OfType<string>()] : []; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return []; }
    }
}
