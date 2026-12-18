using System.Windows.Media.Imaging;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.PreviewVariants;

namespace WpfStudio.App.Features.PreviewVariants;

/// <summary>
/// The view the variants are of: its editor document, whose text is read when Render is pressed, its project, and how the
/// designer renders it (its artboard size, view type and application resources).
/// </summary>
public sealed record PreviewVariantView(DocumentState Document, ViewSnapshotProject Project, SnapshotSettings Settings, IReadOnlyList<string>? SymbolDirectories = null);

/// <summary>What WPF › Preview variants… needs from the shell.</summary>
public interface IPreviewVariantHost
{
    /// <summary>The open solution or folder, whose last choices are remembered; null when nothing is open.</summary>
    string? WorkspacePath { get; }
    CancellationToken Lifetime { get; }
    /// <summary>The active XAML view as the designer would render it, or null and why there is none. UI thread.</summary>
    PreviewVariantView? ActiveView(out string? problem);
    /// <summary>The text of every open XAML editor by full path, so an open theme is used as it is in the editor. UI thread.</summary>
    IReadOnlyDictionary<string, string> OpenXamlTexts();
    Task<string?> PickFolderAsync(string title, string? initialDirectory);
    /// <summary>False when another application holds the clipboard.</summary>
    bool CopyImage(BitmapSource image);
    void ReportStatus(string status);
    /// <summary>The overlay opened or closed: the designer's native preview must not draw over it.</summary>
    void PreviewVariantsOverlayChanged(bool isOpen);
    Task<PreviewVariantChoices?> LoadChoicesAsync(string workspacePath, CancellationToken token);
    Task SaveChoicesAsync(string workspacePath, PreviewVariantChoices choices, CancellationToken token);
}
