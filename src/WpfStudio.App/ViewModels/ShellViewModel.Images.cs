using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>Image tabs beside the editors: which tab is in front, whatever it holds, and what closing one leads to.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The file tab in front; null while a workbench or the start page is.</summary>
    public IDocumentTab? ActiveTab => (IDocumentTab?)ActiveDocument ?? Images.Active;

    /// <summary>Every open file, pinned ones first and else in the order it was opened, which is the order of the tabs until they are dragged.</summary>
    public IReadOnlyList<IDocumentTab> OpenTabs => _openTabs;
    private readonly ObservableCollection<IDocumentTab> _openTabs = [];
    private IDocumentTab? FindTab(string path) => _openTabs.FirstOrDefault(tab => tab.ContentId.Equals(path, StringComparison.OrdinalIgnoreCase));

    private void TabsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        var open = Documents.Concat<IDocumentTab>(Images.Items).ToHashSet();
        foreach (var closed in _openTabs.Where(tab => !open.Contains(tab)).ToArray()) _openTabs.Remove(closed);
        foreach (var opened in open.Except(_openTabs).ToArray()) _openTabs.Add(opened);
    }

    private void InitializeImages()
    {
        // Before anything that reads the list when a tab opens or closes.
        Documents.CollectionChanged += TabsChanged;
        Images.Items.CollectionChanged += TabsChanged;
        Images.Items.CollectionChanged += (_, args) =>
        {
            foreach (var image in args.NewItems?.OfType<ImageDocumentViewModel>() ?? []) RestorePin(image);
        };
        Images.Items.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDocuments));
            OnPropertyChanged(nameof(IsWelcomeVisible));
            NotifyOpenDocumentsChanged();
        };
        Images.PropertyChanged += ActiveImageChanged;
        Images.QuickLook = ShowImageInQuickLookAsync;
    }

    private void ActiveImageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ImageDocumentsViewModel.Active) || Images.Active is not { } image) return;
        ActiveWorkbench = null;
        ActiveDocument = null;
        RememberRecent(image.FilePath);
        NotifyActiveDocumentChanged();
    }

    public void CloseImage(ImageDocumentViewModel image)
    {
        var active = ReferenceEquals(Images.Active, image);
        DocumentSessions.CloseImage(image);
        if (active) ActivateRecentTab();
    }

    /// <summary>Returns to the file that was in front before, as long as it is still open.</summary>
    private void ActivateRecentTab() => ActivateTab(_recentFiles.Select(FindTab).FirstOrDefault(tab => tab is not null) ?? _openTabs.LastOrDefault());

    private void ActivateTab(IDocumentTab? tab)
    {
        if (tab is EditorViewModel editor) ActiveDocument = editor;
        else if (tab is ImageDocumentViewModel image) Images.Active = image;
    }
}
