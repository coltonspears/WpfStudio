using System.Collections.Specialized;
using System.ComponentModel;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>Image tabs beside the editors: which tab is in front, whatever it holds, and what closing one leads to.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The file tab in front; null while a workbench or the start page is.</summary>
    public IDocumentTab? ActiveTab => (IDocumentTab?)ActiveDocument ?? Images.Active;

    /// <summary>Every open file in the order it was opened, which is the order of the tabs until they are dragged.</summary>
    public IReadOnlyList<IDocumentTab> OpenTabs => _openTabs;
    private readonly List<IDocumentTab> _openTabs = [];
    private void TabsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        var open = Documents.Concat<IDocumentTab>(Images.Items).ToHashSet();
        _openTabs.RemoveAll(tab => !open.Contains(tab));
        _openTabs.AddRange(open.Except(_openTabs).ToArray());
    }

    private void InitializeImages()
    {
        // Before anything that reads the list when a tab opens or closes.
        Documents.CollectionChanged += TabsChanged; Images.Items.CollectionChanged += TabsChanged;
        Images.Items.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(HasDocuments)); OnPropertyChanged(nameof(IsWelcomeVisible)); NotifyOpenDocumentsChanged(); };
        Images.PropertyChanged += ActiveImageChanged;
    }

    private void ActiveImageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ImageDocumentsViewModel.Active) || Images.Active is not { } image) return;
        ActiveWorkbench = null; ActiveDocument = null;
        RememberRecent(image.FilePath);
        NotifyActiveDocumentChanged();
    }

    public void CloseImage(ImageDocumentViewModel image)
    {
        var active = ReferenceEquals(Images.Active, image);
        Images.Close(image);
        if (active) ActivateRecentTab();
    }

    /// <summary>Returns to the file that was in front before, as long as it is still open.</summary>
    private void ActivateRecentTab()
    {
        var next = _recentFiles.Select(path => _openTabs.FirstOrDefault(tab => tab.ContentId.Equals(path, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(tab => tab is not null) ?? _openTabs.LastOrDefault();
        if (next is EditorViewModel editor) ActiveDocument = editor;
        else if (next is ImageDocumentViewModel image) Images.Active = image;
    }
}
