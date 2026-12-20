using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.History;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.History;

/// <summary>What the local history overlay needs from the shell: the open editors and a few shell services.</summary>
public interface ILocalHistoryHost
{
    IUserDialogService Dialogs { get; }
    IClipboardService Clipboard { get; }
    IDesktopService Desktop { get; }
    /// <summary>Runs an operation, reporting a failure in the status bar and Output instead of faulting the caller.</summary>
    Task GuardAsync(Func<Task> action);
    void ReportStatus(string status);
    /// <summary>The editor text of an open document; null when the file is not open.</summary>
    string? EditorText(string path);
    /// <summary>The documents with unsaved edits, as path, editor text and the encoding the file is saved in.</summary>
    IReadOnlyList<(string Path, string Text, Encoding Encoding)> UnsavedDocuments();
    Task OpenDocumentAsync(string path);
    /// <summary>
    /// Opens the file and replaces its editor text with <paramref name="text"/> as one undoable edit, without saving,
    /// after keeping the text it replaces. False when the editor cannot take it (read-only, or already that text).
    /// </summary>
    Task<bool> ReplaceEditorTextAsync(string path, string text);
    /// <summary>The overlay opened or closed.</summary>
    void LocalHistoryOpenChanged();
}

/// <summary>A choice in one of the overlay's dropdowns.</summary>
public sealed record LocalHistoryChoice<T>(T Value, string Label);

/// <summary>One kept version as the overlay lists it.</summary>
public sealed class LocalHistoryItem
{
    public LocalHistoryItem(LocalHistoryEntry entry, string fullPath, LocalHistoryEntry? previous, DateTimeOffset now, bool isMissing)
    {
        Entry = entry;
        FullPath = fullPath;
        Previous = previous;
        IsMissing = isMissing;
        Day = LocalHistoryText.Day(entry.Time, now);
        When = LocalHistoryText.When(entry.Time, now);
        Time = TimeZoneInfo.ConvertTime(entry.Time, TimeZoneInfo.Local).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        Reason = LocalHistoryText.Reason(entry.Reason);
        AddedText = entry.Added > 0 ? $"+{entry.Added}" : "";
        RemovedText = entry.Removed > 0 ? $"−{entry.Removed}" : "";
        var slash = entry.Path.LastIndexOf('/');
        FileName = slash < 0 ? entry.Path : entry.Path[(slash + 1)..];
        Folder = slash < 0 ? "" : entry.Path[..slash];
    }

    public LocalHistoryEntry Entry { get; }
    public string FullPath { get; }
    /// <summary>The version of the same file kept before this one, for "compare with the version before".</summary>
    public LocalHistoryEntry? Previous { get; }
    /// <summary>The day the list groups this version under: "Today", "Yesterday", "Monday 14 December".</summary>
    public string Day { get; }
    /// <summary>The file no longer exists on disk.</summary>
    public bool IsMissing { get; }
    /// <summary>"10:42 · 3 min ago".</summary>
    public string When { get; }
    /// <summary>"10:42".</summary>
    public string Time { get; }
    public string Reason { get; }
    public string AddedText { get; }
    public string RemovedText { get; }
    public string? Label => Entry.Label;
    public bool HasLabel => Entry.Label is not null;
    public string FileName { get; }
    /// <summary>The folder relative to the workspace, with forward slashes; empty at the top.</summary>
    public string Folder { get; }
}

/// <summary>
/// The local history overlay. For one file it lists the kept versions by day and shows the selected one as a diff
/// against the current text or the version before it; for the workspace it lists the newest versions of every file,
/// deleted files included, with a filter. Restoring replaces editor text as one undoable edit and never saves.
/// </summary>
public sealed partial class LocalHistoryViewModel : ObservableObject
{
    /// <summary>The workspace view lists at most this many versions; the filter finds older ones.</summary>
    public const int WorkspaceListLimit = 500;
    private const string AnyTime = "Any time";
    private readonly ILocalHistoryHost _host;
    private readonly LocalHistoryCapture _capture;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal); // By content hash.
    private IReadOnlyList<LocalHistoryEntry> _entries = [];
    private HashSet<string> _missing = new(LocalHistoryStore.PathComparer);
    private int _load, _diffLoad;
    private bool _loadingSettings;

    public LocalHistoryViewModel(ILocalHistoryHost host, LocalHistoryCapture capture, TimeProvider? time = null)
    {
        _host = host;
        _capture = capture;
        _time = time ?? TimeProvider.System;
        _capture.RecorderChanged += () =>
        {
            if (IsOpen) Close();
        };
    }

    private LocalHistoryRecorder? Recorder => _capture.Recorder;

    /// <summary>Replaced in one notification: the list groups by day, and grouping re-sorts on every single add.</summary>
    public BulkObservableCollection<LocalHistoryItem> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => _host.LocalHistoryOpenChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsFileView))]
    public partial bool IsWorkspaceView { get; private set; }

    public bool IsFileView => !IsWorkspaceView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? FilePath { get; private set; }

    public string Title => IsWorkspaceView ? "Local history of the workspace" : $"Local history of {Path.GetFileName(FilePath)}";

    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    public bool IsEmpty => Items.Count == 0 && !IsLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreLabel), nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(CopyTextCommand), nameof(OpenFileHistoryCommand))]
    public partial LocalHistoryItem? SelectedItem { get; set; }

    partial void OnSelectedItemChanged(LocalHistoryItem? value) => LoadDiffAsync().Forget(fault => _host.ReportStatus(fault.Message));
    public bool HasSelection => SelectedItem is not null;
    public string RestoreLabel => SelectedItem is { IsMissing: true } && _host.EditorText(SelectedItem.FullPath) is null ? "Restore file" : "Restore this version";

    /// <summary>What the selected version is compared with: 0 the current text, 1 the version kept before it.</summary>
    public IReadOnlyList<string> CompareChoices { get; } = ["Compare with the current text", "Compare with the version before"];

    [ObservableProperty]
    public partial int CompareIndex { get; set; }

    partial void OnCompareIndexChanged(int value) => LoadDiffAsync().Forget(fault => _host.ReportStatus(fault.Message));

    [ObservableProperty]
    public partial string? DiffBefore { get; private set; }

    [ObservableProperty]
    public partial string? DiffAfter { get; private set; }

    [ObservableProperty]
    public partial string? DiffPath { get; private set; }

    [ObservableProperty]
    public partial string? DiffMessage { get; private set; }

    [ObservableProperty]
    public partial string DiffOldLabel { get; private set; } = "This version";

    [ObservableProperty]
    public partial string DiffNewLabel { get; private set; } = "Current text";

    public IReadOnlyList<LocalHistoryChoice<int>> RetentionChoices { get; } = [.. LocalHistoryLimits.RetentionChoices.Select(days => new LocalHistoryChoice<int>(days, $"Keep history for {days} days"))];

    [ObservableProperty]
    public partial int RetentionDays { get; set; } = LocalHistoryLimits.DefaultRetentionDays;

    partial void OnRetentionDaysChanged(int oldValue, int newValue)
    {
        if (_loadingSettings || Recorder is not { } recorder) return;
        RetentionChange = _host.GuardAsync(async () =>
        {
            // A shorter period removes kept versions at once: the user is told how many, of how many files, and may keep them.
            if (newValue < oldValue)
            {
                var forecast = await recorder.RunAsync((store, token) => store.ForecastPruneAsync(store.Limits with { RetentionDays = newValue }, token));
                if (LocalHistoryText.ShorterRetentionQuestion(newValue, forecast) is { } question && !await _host.Dialogs.ConfirmAsync("Keep history for less time", question))
                {
                    _loadingSettings = true;
                    try
                    {
                        RetentionDays = oldValue;
                    }
                    finally
                    {
                        _loadingSettings = false;
                    }
                    _host.ReportStatus($"Local history still keeps versions for {oldValue} days");
                    return;
                }
            }
            await recorder.RunAsync(async (store, token) =>
            {
                await store.SetRetentionDaysAsync(newValue, token);
                return true;
            });
            recorder.PruneSoon();
            _host.ReportStatus($"Local history keeps versions for {newValue} days");
        });
        RetentionChange.Forget();
    }

    /// <summary>The latest change of the retention period, for tests to wait on.</summary>
    internal Task RetentionChange { get; private set; } = Task.CompletedTask;

    /// <summary>Where this workspace's history is kept, shown in the footer.</summary>
    public string Folder => Recorder?.Store.Folder ?? "";
    public string PrivacyText { get; } = "Kept on this computer only and never sent anywhere. " + LocalHistoryRules.Summary;

    // The workspace view's filters.
    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value)
    {
        if (IsWorkspaceView) ShowEntries();
    }

    public ObservableCollection<LocalHistoryChoice<DateTimeOffset?>> SinceChoices { get; } = [];

    [ObservableProperty]
    public partial LocalHistoryChoice<DateTimeOffset?>? Since { get; set; }

    partial void OnSinceChanged(LocalHistoryChoice<DateTimeOffset?>? value)
    {
        if (IsWorkspaceView) ShowEntries();
    }

    [ObservableProperty]
    public partial bool OnlyDeleted { get; set; }

    partial void OnOnlyDeletedChanged(bool value)
    {
        if (IsWorkspaceView) ShowEntries();
    }

    /// <summary>Opens the overlay on the versions of one file.</summary>
    public async Task ShowFileAsync(string path)
    {
        if (Recorder is not { } recorder)
        {
            _host.ReportStatus("Open a solution or project to keep a local history of its files");
            return;
        }
        path = Path.GetFullPath(path);
        IsWorkspaceView = false;
        FilePath = path;
        CompareIndex = 0;
        var relative = recorder.Store.RelativePath(path);
        Subtitle = relative is null ? path : relative;
        EmptyText = relative is null ? "This file is outside the workspace folder, so no history is kept for it."
            : LocalHistoryRules.IsExcluded(relative) ? "No history is kept for this file. " + LocalHistoryRules.Summary
            : "No versions of this file are kept yet. A version is kept when you open, save or reload it, and before WpfStudio or another program changes it.";
        IsOpen = true;
        await LoadAsync(recorder);
    }

    /// <summary>Opens the overlay on the newest versions across the workspace.</summary>
    public async Task ShowWorkspaceAsync()
    {
        if (Recorder is not { } recorder)
        {
            _host.ReportStatus("Open a solution or project to keep a local history of its files");
            return;
        }
        IsWorkspaceView = true;
        FilePath = null;
        CompareIndex = 0;
        Subtitle = recorder.Store.WorkspaceFolder;
        EmptyText = "No versions are kept yet. A version is kept when you open, save or reload a file, and before WpfStudio or another program changes it.";
        IsOpen = true;
        await LoadAsync(recorder);
    }

    private async Task LoadAsync(LocalHistoryRecorder recorder)
    {
        var load = ++_load;
        IsLoading = true;
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            // What was queued just before, such as the save that came right before opening this, is listed too.
            await recorder.FlushAsync();
            await recorder.Store.LoadSettingsAsync();
            var snapshot = await recorder.Store.ReadAsync();
            var relative = FilePath is { } path ? recorder.Store.RelativePath(path) : null;
            var entries = IsWorkspaceView ? snapshot.Entries : snapshot.Entries.Where(entry => LocalHistoryStore.PathComparer.Equals(entry.Path, relative)).ToArray();
            // Which files are gone is read off the UI thread; a workspace can have history for thousands of files.
            var missing = await Task.Run(() => entries.Select(entry => entry.Path).Distinct(LocalHistoryStore.PathComparer)
                .Where(file => recorder.Store.FullPath(file) is not { } full || !File.Exists(full)).ToHashSet(LocalHistoryStore.PathComparer));
            if (load != _load || !ReferenceEquals(recorder, Recorder)) return;
            _entries = entries;
            _missing = missing;
            _loadingSettings = true;
            try
            {
                RetentionDays = recorder.Store.Limits.RetentionDays;
            }
            finally
            {
                _loadingSettings = false;
            }
            SinceChoices.Clear();
            SinceChoices.Add(new(null, AnyTime));
            foreach (var label in snapshot.Labels) SinceChoices.Add(new(label.Time, $"Changed since “{label.Name}” ({LocalHistoryText.When(label.Time, _time.GetUtcNow())})"));
            Since = SinceChoices[0];
            OnPropertyChanged(nameof(Folder));
            ShowEntries();
        }
        finally
        {
            if (load == _load)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    /// <summary>Fills the list from the loaded versions, applying the workspace view's filters.</summary>
    private void ShowEntries()
    {
        if (Recorder is not { } recorder) return;
        var now = _time.GetUtcNow();
        // Newest first, so the version after an entry in its file's list is the one kept before it.
        var previous = new Dictionary<string, LocalHistoryEntry>(LocalHistoryStore.PathComparer);
        var before = new Dictionary<LocalHistoryEntry, LocalHistoryEntry?>(ReferenceEqualityComparer.Instance);
        foreach (var entry in _entries.Reverse())
        {
            before[entry] = previous.GetValueOrDefault(entry.Path);
            previous[entry.Path] = entry;
        }
        IEnumerable<LocalHistoryEntry> shown = _entries;
        if (IsWorkspaceView)
        {
            var since = Since?.Value;
            shown = shown.Where(entry => LocalHistoryText.Matches(entry, Filter, since));
            // A deleted file is listed once, with its last version.
            if (OnlyDeleted) shown = shown.Where(entry => _missing.Contains(entry.Path)).DistinctBy(entry => entry.Path, LocalHistoryStore.PathComparer);
            shown = shown.Take(WorkspaceListLimit);
        }
        var selected = SelectedItem?.Entry.Id;
        Items.ReplaceAll(shown.Select(entry => recorder.Store.FullPath(entry.Path) is { } full ? new LocalHistoryItem(entry, full, before.GetValueOrDefault(entry), now, _missing.Contains(entry.Path)) : null)
            .OfType<LocalHistoryItem>().ToArray());
        SelectedItem = Items.FirstOrDefault(item => item.Entry.Id == selected) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        if (IsWorkspaceView)
            Subtitle = _entries.Count == 0 ? recorder.Store.WorkspaceFolder
                : Items.Count == _entries.Count ? $"{_entries.Count} version{(_entries.Count == 1 ? "" : "s")} of {_entries.Select(entry => entry.Path).Distinct(LocalHistoryStore.PathComparer).Count()} files"
                : $"{Items.Count} of {_entries.Count} versions shown";
    }

    private async Task<string?> TextOfAsync(LocalHistoryEntry entry)
    {
        if (_texts.TryGetValue(entry.Hash, out var cached)) return cached;
        if (Recorder is not { } recorder) return null;
        var text = await recorder.Store.ReadTextAsync(entry);
        if (text is null) return null;
        // A few versions are enough to step through the list without reading them again.
        if (_texts.Count >= 16) _texts.Clear();
        return _texts[entry.Hash] = text;
    }

    private async Task LoadDiffAsync()
    {
        var load = ++_diffLoad;
        var item = SelectedItem;
        if (item is null)
        {
            DiffBefore = DiffAfter = DiffPath = null;
            DiffMessage = null;
            return;
        }
        var text = await TextOfAsync(item.Entry);
        if (load != _diffLoad) return;
        DiffPath = item.FullPath;
        if (text is null)
        {
            DiffBefore = DiffAfter = null;
            DiffMessage = "The text of this version is no longer kept. It was removed when the history was pruned or cleared.";
            return;
        }
        if (CompareIndex == 1)
        {
            var older = item.Previous is { } previous ? await TextOfAsync(previous) : null;
            if (load != _diffLoad) return;
            DiffOldLabel = item.Previous is { } earlier ? "Version before · " + LocalHistoryText.When(earlier.Time, _time.GetUtcNow()) : "No earlier version is kept";
            DiffNewLabel = "This version · " + item.Time;
            DiffMessage = null;
            DiffBefore = older ?? "";
            DiffAfter = text;
            return;
        }
        var current = _host.EditorText(item.FullPath);
        var label = "Current text in the editor";
        if (current is null)
        {
            current = await ReadDiskAsync(item.FullPath);
            label = current is null ? "File deleted" : "On disk now";
            if (load != _diffLoad) return;
        }
        DiffOldLabel = "This version · " + item.Time;
        DiffNewLabel = label;
        DiffMessage = null;
        DiffBefore = text;
        DiffAfter = current ?? "";
    }

    private static async Task<string?> ReadDiskAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return WpfStudio.Core.Text.TextEncoding.Decode(await File.ReadAllBytesAsync(path)).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool CanUseSelection() => SelectedItem is not null;

    /// <summary>
    /// Puts the selected version back. An existing or open file gets it as its editor text, as one undoable edit that is
    /// not saved; a deleted file is written again and opened.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseSelection))]
    private Task RestoreAsync() => _host.GuardAsync(async () =>
    {
        if (SelectedItem is not { } item) return;
        var text = await TextOfAsync(item.Entry);
        if (text is null)
        {
            _host.ReportStatus("The text of this version is no longer kept");
            return;
        }
        var name = item.FileName;
        if (_host.EditorText(item.FullPath) is null && !File.Exists(item.FullPath))
        {
            // Nothing on disk or in an editor can be overwritten: write the file again, in the encoding and with the byte order mark it had.
            await AtomicFile.WriteAsync(item.FullPath, WpfStudio.Core.Text.TextEncoding.Encode(text, item.Entry.Encoding ?? new UTF8Encoding(false)).Bytes);
            Close();
            await _host.OpenDocumentAsync(item.FullPath);
            _host.ReportStatus($"Restored {name} from its version of {item.Time}");
            return;
        }
        if (!await _host.ReplaceEditorTextAsync(item.FullPath, text)) return;
        Close();
        _host.ReportStatus($"Restored {name} to its version of {item.Time}. Ctrl+Z undoes it; the text it replaced is kept in the local history.");
    });

    [RelayCommand(CanExecute = nameof(CanUseSelection))]
    private Task CopyTextAsync() => _host.GuardAsync(async () =>
    {
        if (SelectedItem is not { } item) return;
        var text = await TextOfAsync(item.Entry);
        if (text is null)
        {
            _host.ReportStatus("The text of this version is no longer kept");
            return;
        }
        _host.ReportStatus(_host.Clipboard.TrySetText(text) ? $"Copied the version of {item.Time} of {item.FileName}" : "Another program is using the clipboard. Try again.");
    });

    /// <summary>From the workspace view: the selected file's own history.</summary>
    [RelayCommand(CanExecute = nameof(CanUseSelection))]
    private Task OpenFileHistoryAsync() => SelectedItem is { } item ? _host.GuardAsync(() => ShowFileAsync(item.FullPath)) : Task.CompletedTask;

    [RelayCommand]
    private Task ShowWorkspaceHistoryAsync() => _host.GuardAsync(ShowWorkspaceAsync);

    /// <summary>Names this moment for the whole workspace, keeping the unsaved text of open files with it.</summary>
    [RelayCommand]
    public Task PutLabelAsync() => _host.GuardAsync(async () =>
    {
        if (Recorder is not { } recorder)
        {
            _host.ReportStatus("Open a solution or project to keep a local history of its files");
            return;
        }
        var name = await _host.Dialogs.PromptAsync("Put a label", "Name this moment in the local history of the workspace, for example “before trying the new layout”. Later, the workspace history can show only what changed since.");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        foreach (var (path, text, encoding) in _host.UnsavedDocuments()) recorder.Record(path, text, LocalHistoryReason.Label, label: name, encoding: encoding);
        await recorder.AddLabelAsync(name);
        _host.ReportStatus($"Put the label “{name}” on the local history");
        if (IsOpen && ReferenceEquals(recorder, Recorder)) await LoadAsync(recorder);
    });

    [RelayCommand]
    private Task OpenHistoryFolderAsync() => _host.GuardAsync(() =>
    {
        if (Recorder is not { } recorder) return Task.CompletedTask;
        Directory.CreateDirectory(recorder.Store.Folder);
        _host.Desktop.Reveal(recorder.Store.Folder);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task ClearAsync() => _host.GuardAsync(async () =>
    {
        if (Recorder is not { } recorder) return;
        if (!await _host.Dialogs.ConfirmAsync("Clear local history", "Delete every kept version of every file in this workspace? Your files are not changed. This cannot be undone.")) return;
        await recorder.RunAsync(async (store, token) =>
        {
            await store.ClearAsync(token);
            return true;
        });
        _texts.Clear();
        _host.ReportStatus("Cleared the local history of this workspace");
        if (IsOpen && ReferenceEquals(recorder, Recorder)) await LoadAsync(recorder);
    });

    [RelayCommand]
    public void Close()
    {
        _load++;
        _diffLoad++;
        IsOpen = false;
        Items.Clear();
        SelectedItem = null;
        _entries = [];
        _texts.Clear();
        DiffBefore = DiffAfter = null;
    }
}
