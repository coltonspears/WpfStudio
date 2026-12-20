using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// The open image tabs. Images are not documents of the <see cref="Core.Documents.DocumentStore"/>: they have no text, are
/// never unsaved, and follow their file on disk by themselves. The shell keeps at most one tab active, here or among its editors.
/// </summary>
public sealed partial class ImageDocumentsViewModel : ObservableObject, IDisposable
{
    private readonly Func<string, string> _locationOf;
    private readonly CancellationToken _lifetime;
    private readonly IOpenDocumentWatcher _watcher;

    /// <param name="locationOf">A file's folder as the bar above a document shows it.</param>
    /// <param name="failed">Receives a fault of work nobody awaits, on any thread.</param>
    public ImageDocumentsViewModel(IUiDispatcher dispatcher, OpenDocumentWatcherFactory watch, Func<string, string> locationOf, Action<Exception> failed, CancellationToken lifetime)
    {
        _locationOf = locationOf;
        _lifetime = lifetime;
        _watcher = watch(() => dispatcher.Post(() => RefreshAsync().Forget(failed)));
        Items.CollectionChanged += (_, _) => _watcher.Watch(Items.Select(image => image.FilePath));
    }

    /// <summary>The open images, in the order they were opened.</summary>
    public ObservableCollection<ImageDocumentViewModel> Items { get; } = [];

    [ObservableProperty]
    public partial ImageDocumentViewModel? Active { get; set; }

    /// <summary>What a tab's Quick look button does with its file; the shell sets it once it has an overlay to show.</summary>
    public Func<string, Task>? QuickLook { get; set; }

    public ImageDocumentViewModel? Find(string path) => Items.FirstOrDefault(image => image.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Shows an image, in the tab it already has or in a new one. A file that turns out to be no image says so in its tab.</summary>
    public async Task OpenAsync(string path)
    {
        path = Path.GetFullPath(path);
        if (Find(path) is { } open)
        {
            Active = open;
            return;
        }
        if (!File.Exists(path)) throw new FileNotFoundException($"{path} no longer exists.", path);
        var image = new ImageDocumentViewModel(path) { Location = _locationOf(path), QuickLook = file => QuickLook?.Invoke(file) ?? Task.CompletedTask };
        Items.Add(image);
        Active = image;
        await image.LoadAsync(_lifetime);
    }

    public void Close(ImageDocumentViewModel image)
    {
        Items.Remove(image);
        if (ReferenceEquals(Active, image)) Active = null;
    }

    /// <summary>Reads the images that changed on disk again; there are never edits of theirs to lose.</summary>
    public Task RefreshAsync() => Task.WhenAll(Items.ToArray().Select(image => image.RefreshAsync(_lifetime)));

    public void RefreshLocations()
    {
        foreach (var image in Items) image.Location = _locationOf(image.FilePath);
    }

    public void Dispose() => _watcher.Dispose();
}
