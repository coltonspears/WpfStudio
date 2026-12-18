using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Quick look for pictures and other binary files the editor does not open, and the shell's side of the Markdown
/// preview. The overlay's model is created the first time it is asked for.
/// </summary>
public sealed partial class ShellViewModel : IQuickLookHost
{
    private QuickLookViewModel? _quickLook;

    /// <summary>The quick look overlay.</summary>
    public QuickLookViewModel QuickLook => _quickLook ??= CreateQuickLook();

    private QuickLookViewModel CreateQuickLook()
    {
        var quickLook = new QuickLookViewModel(this);
        // The designer's native preview draws above WPF content; it hides while any overlay is open. Another overlay
        // closing must not bring it back over this one.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && quickLook.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        return quickLook;
    }

    /// <summary>Opening a binary file shows it in quick look; false when the file is gone, and the caller says why.</summary>
    async Task<bool> IDocumentSessionHost.QuickLookAsync(string path)
    {
        if (!File.Exists(path)) return false;
        await QuickLook.ShowAsync(path);
        return true;
    }

    IClipboardService IQuickLookHost.Clipboard => _clipboard;
    IDesktopService IQuickLookHost.Desktop => _desktop;
    void IQuickLookHost.ReportStatus(string status) => Status = status;

    /// <summary>The same pack URI as WPF › Show pack URI, for the project that compiles the file.</summary>
    string? IQuickLookHost.PackUri(string path, out string problem)
    {
        problem = "";
        try
        {
            var owner = ResolveAssetOwner(path);
            var logicalPath = owner.Files.First(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).LogicalPath;
            return ProjectFileEditor.PackUri(owner.ProjectPath, path, owner.AssemblyName, logicalPath);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException or System.Xml.XmlException)
        {
            problem = exception.Message;
            return null;
        }
    }

    async Task IQuickLookHost.OpenAsTextAsync(string path)
    {
        var document = _store.Find(path) ?? await _store.OpenAsync(path);
        AddDocument(document);
    }

    void IQuickLookHost.QuickLookOpenChanged()
    {
        if (QuickLook.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }

    /// <summary>View › Toggle Markdown preview: text, text and preview side by side, preview only.</summary>
    [RelayCommand]
    private void ToggleMarkdownPreview()
    {
        if (ActiveDocument?.MarkdownPreview is not { } preview) { Status = "Open a Markdown file to preview it"; return; }
        preview.CycleCommand.Execute(null);
    }
}
