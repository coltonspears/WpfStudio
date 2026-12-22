using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using WpfStudio.Core.Files.QuickLook;

namespace WpfStudio.App.Features.QuickLook;

/// <summary>What quick look asks of Windows beyond the shared desktop and clipboard services: a picture on the clipboard and a file in its own app.</summary>
public interface IQuickLookDesktop
{
    /// <summary>False when the clipboard could not be written, usually because another application holds it open.</summary>
    bool TrySetImage(BitmapSource image);
    /// <summary>Opens a file in the program Windows associates with it. Only pictures, PDF documents and fonts: anything else might run.</summary>
    void OpenWithDefaultApp(string path);
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "Owns quick look's picture clipboard and opening a picture or document in its associated app (C8); never a program or script.")]
public sealed class QuickLookDesktop : IQuickLookDesktop
{
    public static QuickLookDesktop Shared { get; } = new();

    public bool TrySetImage(BitmapSource image)
    {
        try
        {
            Clipboard.SetImage(image);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            return false;
        }
    }

    public void OpenWithDefaultApp(string path)
    {
        if (!QuickLookFileTypes.OpensInViewer(path)) throw new InvalidOperationException("Only pictures, PDF documents and fonts are opened from quick look.");
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
