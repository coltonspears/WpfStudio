using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core;

namespace WpfStudio.App.Services;

/// <summary>One folder on Settings › Symbol directories.</summary>
public sealed partial class SymbolDirectoryEntry(string path) : ObservableObject
{
    public string Path { get; } = path;

    /// <summary>The folder was not there when it was last looked for. It stays listed, and is searched again once it is back.</summary>
    [ObservableProperty]
    public partial bool IsMissing { get; set; }

    // Properties the row's buttons bind to, not a command's CanExecute: WPF asks that before the row has given the button its parameter.
    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }
}

/// <summary>
/// Settings › Symbol directories: folders searched, in order, for assemblies that a project's build output and its
/// references do not provide. One instance, from the container, is shared by the settings page and what searches the
/// folders; the XAML designer is the first to. <see cref="Load"/> and <see cref="ToSettings"/> map the list to the
/// saved settings file.
/// </summary>
public sealed partial class SymbolPreferences(IFileDialogService files) : ObservableObject
{
    public ObservableCollection<SymbolDirectoryEntry> Directories { get; } = [];

    /// <summary>Why the folder last chosen was not added.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = "";

    public bool HasDirectories => Directories.Count > 0;

    /// <summary>The folders in the order they are searched.</summary>
    public IReadOnlyList<string> Paths => [.. Directories.Select(entry => entry.Path)];

    /// <summary>Raised when the list has changed: what searches the folders follows it, and the shell saves it.</summary>
    public event Action? Changed;

    public void Load(SymbolSettings settings)
    {
        Directories.Clear();
        // A list edited by hand is searched the way it is shown: without repeats, relative paths and network folders.
        foreach (var directory in SymbolDirectories.Normalize(settings.Directories)) Directories.Add(new(directory));
        Message = "";
        ListChanged();
    }

    public SymbolSettings ToSettings() => new() { Directories = [.. Paths] };

    [RelayCommand]
    private async Task AddAsync()
    {
        // Libraries tend to sit side by side, so the next folder is looked for beside the last one.
        var beside = Directories.LastOrDefault()?.Path is { } last ? Path.GetDirectoryName(last) : null;
        if (await files.OpenFolderAsync("Add a symbol directory", beside) is { } folder && Add(folder)) await RefreshAsync();
    }

    /// <summary>Adds a folder to the end of the list. False, with <see cref="Message"/> saying why, when it cannot be searched or is listed already.</summary>
    public bool Add(string? path)
    {
        if (!SymbolDirectories.TryNormalize(path, out var directory, out var error))
        {
            Message = error;
            return false;
        }
        if (Directories.Any(entry => string.Equals(entry.Path, directory, StringComparison.OrdinalIgnoreCase)))
        {
            Message = $"{directory} is already in the list.";
            return false;
        }
        if (Directories.Count >= SymbolDirectories.Maximum)
        {
            Message = $"No more than {SymbolDirectories.Maximum} folders are searched. Remove one first.";
            return false;
        }
        Directories.Add(new(directory));
        Message = "";
        ListChanged();
        return true;
    }

    [RelayCommand]
    private void Remove(SymbolDirectoryEntry? entry)
    {
        if (entry is null || !Directories.Remove(entry)) return;
        Message = "";
        ListChanged();
    }

    /// <summary>Earlier in the list is searched first, so this decides which copy of a library is found.</summary>
    [RelayCommand]
    private void MoveUp(SymbolDirectoryEntry? entry) => Move(entry, -1);

    [RelayCommand]
    private void MoveDown(SymbolDirectoryEntry? entry) => Move(entry, 1);

    private void Move(SymbolDirectoryEntry? entry, int by)
    {
        int index = entry is null ? -1 : Directories.IndexOf(entry);
        if (index < 0 || index + by < 0 || index + by >= Directories.Count) return;
        Directories.Move(index, index + by);
        ListChanged();
    }

    /// <summary>
    /// Looks for each folder again and marks the ones that are gone. Off the calling thread: a folder on a drive that
    /// went away can take seconds to answer.
    /// </summary>
    public async Task RefreshAsync()
    {
        int look = Interlocked.Increment(ref _looks);
        var entries = Directories.ToArray();
        var missing = await Task.Run(() => entries.Select(entry => !Directory.Exists(entry.Path)).ToArray());
        // An earlier look that took longer, on a drive that was slow to answer, must not undo what a later one found.
        if (look != Volatile.Read(ref _looks)) return;
        for (int index = 0; index < entries.Length; index++) entries[index].IsMissing = missing[index];
    }

    private int _looks;

    private void ListChanged()
    {
        for (int index = 0; index < Directories.Count; index++)
        {
            Directories[index].CanMoveUp = index > 0;
            Directories[index].CanMoveDown = index < Directories.Count - 1;
        }
        OnPropertyChanged(nameof(HasDirectories));
        Changed?.Invoke();
    }
}
