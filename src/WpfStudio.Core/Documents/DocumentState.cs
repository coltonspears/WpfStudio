using CommunityToolkit.Mvvm.ComponentModel;
using System.Text;

namespace WpfStudio.Core.Documents;

public sealed partial class DocumentState : ObservableObject
{
    public DocumentState(string path, string text, Encoding? encoding = null, string? diskHash = null)
    {
        Path = System.IO.Path.GetFullPath(path);
        SavedText = text;
        Content = text;
        Encoding = encoding ?? new UTF8Encoding(false);
        DiskHash = diskHash;
        Version = 1;
    }
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    /// <summary>The tab title: • marks unsaved edits, ⚠ a disk version changed outside WpfStudio that awaits a choice.</summary>
    public string Title => Name + (IsDirty ? " •" : "") + (HasExternalChange ? " ⚠" : "");
    /// <summary>Set before a save to change the file's encoding, as an .editorconfig charset asks.</summary>
    [ObservableProperty] public partial Encoding Encoding { get; set; }
    /// <summary>
    /// The user chose <see cref="Encoding"/> from the status bar while the file is open. A save then keeps it instead of
    /// switching to the <c>.editorconfig</c> charset.
    /// </summary>
    public bool EncodingChosen { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDirty), nameof(Title))] public partial string? DiskHash { get; private set; }
    public long Version { get; private set; }
    public bool IsDirty => DiskHash == null || Content != SavedText;
    /// <summary>The text last loaded from or written to disk, as far as the editor knows.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDirty), nameof(Title))] public partial string SavedText { get; private set; } = "";
    /// <summary>The text as it was last saved or loaded: what "format only the lines I changed" compares with.</summary>
    public string LastSavedText => SavedText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDirty), nameof(Title))] public partial string Content { get; set; } = "";
    [ObservableProperty] public partial int CaretOffset { get; set; }
    [ObservableProperty] public partial int CaretLine { get; set; } = 1;
    [ObservableProperty] public partial int CaretColumn { get; set; } = 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] public partial bool HasExternalChange { get; set; }
    public event EventHandler? ContentChanged;
    partial void OnContentChanged(string value)
    {
        Version++;
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }
    public void MarkSaved(string hash)
    {
        SavedText = Content;
        DiskHash = hash;
        HasExternalChange = false;
    }
    /// <summary>
    /// Records the disk version without changing the editor text, after the user chose to keep their version of a
    /// file changed outside WpfStudio. The document becomes dirty when the texts differ, and saving replaces the disk
    /// version without another conflict. A null <paramref name="hash"/> means the file was deleted.
    /// </summary>
    public void KeepEditorVersion(string? diskText, string? hash)
    {
        SavedText = diskText ?? "";
        DiskHash = hash;
        HasExternalChange = false;
    }
    /// <summary>Takes the text from disk. It is known as saved by the time <see cref="ContentChanged"/> says it is there.</summary>
    internal void ShowSaved(string text, string hash)
    {
        MarkSavedSnapshot(text, hash);
        Content = text;
    }

    public void MarkSavedSnapshot(string text, string hash)
    {
        SavedText = text;
        DiskHash = hash;
        HasExternalChange = false;
    }
}
