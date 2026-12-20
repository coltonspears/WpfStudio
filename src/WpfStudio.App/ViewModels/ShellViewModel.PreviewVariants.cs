using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.PreviewVariants;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.PreviewVariants;
using WpfStudio.Runtime.Design;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// WPF › Preview variants… as the shell serves it: the overlay, built the first time it opens, and its host. The last
/// choices are kept per solution in the profile, as split views and the snapshot location are.
/// </summary>
public sealed partial class ShellViewModel : IPreviewVariantHost
{
    private WorkspaceStateStore<PreviewVariantChoices>? _previewVariantChoices;

    /// <summary>The preview variants overlay; null until it is first opened.</summary>
    public PreviewVariantsViewModel? PreviewVariants { get; private set; }

    /// <summary>Makes the preview process the variants render in; tests replace it. Never the designer's own.</summary>
    internal Func<IPreviewClient> PreviewVariantClients { get; set; } = () => new PreviewClient();

    /// <summary>WPF › Preview variants…</summary>
    [RelayCommand]
    private Task OpenPreviewVariantsAsync() => GuardAsync(() =>
    {
        if (PreviewVariants is null)
        {
            // Nothing is built for a request that cannot open.
            if (((IPreviewVariantHost)this).ActiveView(out string? problem) is null)
            {
                Status = problem!;
                return Task.CompletedTask;
            }
            var variants = PreviewVariants = new(this, () => PreviewVariantClients());
            OnPropertyChanged(nameof(PreviewVariants));
            Messenger.Register<PreviewVariantsViewModel, WorkspaceChangedMessage>(variants, static (overlay, message) => overlay.WorkspaceChanged(message.Workspace?.Path));
            // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
            Designer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Designer.IsOverlayOpen) && variants.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
        }
        return PreviewVariants.OpenAsync();
    });

    string? IPreviewVariantHost.WorkspacePath => Workspace?.Path;
    CancellationToken IPreviewVariantHost.Lifetime => _lifetime.Token;

    PreviewVariantView? IPreviewVariantHost.ActiveView(out string? problem)
    {
        problem = null;
        if (ActiveDocument is not { } editor || !editor.State.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            problem = "Open a XAML view to see it in other cultures, themes and sizes";
            return null;
        }
        var document = editor.State;
        // The designer's own artboard size, view type and resources when it shows this view.
        if (string.Equals(Designer.SourcePath, document.Path, StringComparison.OrdinalIgnoreCase) && Designer.CaptureViewSnapshot(out _) is { } designed)
            return new(document, designed.Project, designed.Settings, designed.SymbolDirectories);
        var owners = Projects.Where(project => project.Files.Any(file => file.Path.Equals(document.Path, StringComparison.OrdinalIgnoreCase))).ToArray();
        var selected = owners.Where(owner => owner.ProjectPath.Equals(editor.XamlProjectPath, StringComparison.OrdinalIgnoreCase)
            && owner.TargetFramework == editor.XamlProject?.TargetFramework).ToArray();
        var project = selected.Length == 1 ? selected[0] : owners.FirstOrDefault();
        string? assembly = project is null ? null : ProjectDiscovery.FindBuiltAssembly(project, Configuration);
        if (assembly != null && Directory.Exists(assembly)) assembly = Path.Combine(assembly, (project!.AssemblyName ?? project.Name) + ".dll");
        string directory = Path.GetDirectoryName(project?.ProjectPath ?? document.Path) ?? "";
        var owner = project;
        var source = new ViewSnapshotProject(directory, assembly, project?.ProjectAssetsPath,
            owner is null ? null : token => _build.ResolvePreviewReferencesAsync(owner.ProjectPath, Configuration, owner.TargetFramework, token));
        // As the designer opens a view: sized to its root, or 960 × 640 when the root sets no size.
        return new(document, source, new SnapshotSettings(SnapshotSettings.DefaultScenario, 960, 640, SizeToRoot: true), Symbols.Paths);
    }

    IReadOnlyDictionary<string, string> IPreviewVariantHost.OpenXamlTexts()
    {
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in _store.Documents.Where(document => document.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)))
            texts[Path.GetFullPath(document.Path)] = document.Content;
        return texts;
    }

    Task<string?> IPreviewVariantHost.PickFolderAsync(string title, string? initialDirectory) => _files.OpenFolderAsync(title, initialDirectory);
    bool IPreviewVariantHost.CopyImage(BitmapSource image) => QuickLookDesktop.Shared.TrySetImage(image);
    void IPreviewVariantHost.ReportStatus(string status) => Status = status;

    void IPreviewVariantHost.PreviewVariantsOverlayChanged(bool isOpen)
    {
        UpdateDesignerOverlay();
        if (isOpen) Designer.IsOverlayOpen = true;
    }

    async Task<PreviewVariantChoices?> IPreviewVariantHost.LoadChoicesAsync(string workspacePath, CancellationToken token) =>
        (await PreviewVariantChoiceStore.LoadAsync(workspacePath, token)).FirstOrDefault();

    Task IPreviewVariantHost.SaveChoicesAsync(string workspacePath, PreviewVariantChoices choices, CancellationToken token) =>
        PreviewVariantChoiceStore.SaveAsync(workspacePath, [choices], token);

    private WorkspaceStateStore<PreviewVariantChoices> PreviewVariantChoiceStore => _previewVariantChoices ??= new("preview-variants", _paths.DataDirectory);
}
