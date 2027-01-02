using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Compare;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text.Compare;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// File > Compare with: the active editor against another file, an open tab, the clipboard or its saved version, or any two
/// files, each in the shared diff view in a window of its own. The comparison lives in <see cref="CompareSessionViewModel"/>.
/// </summary>
public sealed partial class ShellViewModel : ICompareHost
{
    /// <summary>The palette entries that pick the other side of "Compare with file…" start with this.</summary>
    public const string ComparePalettePrefix = "Compare with: ";
    private const string CompareFileFilter = "All files (*.*)|*.*";
    private AsyncRelayCommand? _compareWithSavedVersion;
    private EditorViewModel? _compareFollowed;
    private bool _compareWithSavedEnabled;
    private bool _comparisonsFollowDocuments;

    /// <summary>The comparisons that are open, each in its own window, until it is closed.</summary>
    public ObservableCollection<CompareSessionViewModel> Comparisons { get; } = [];

    /// <summary>Shows a comparison. Opens a window unless replaced, as tests replace it.</summary>
    internal Action<CompareSessionViewModel>? ComparisonPresenter { get; set; }

    IReadOnlyList<DocumentState> ICompareHost.OpenDocuments => [.. Documents.Select(document => document.State)];
    Task<string?> ICompareHost.PickFileAsync(string title, string? folder) => _files.OpenFileAsync(title, CompareFileFilter, folder);
    Task<bool> ICompareHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    void ICompareHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    /// <summary>
    /// The active editor against another file. With other tabs open the command palette offers them first, then browsing;
    /// with none it goes straight to the file picker, in the active file's folder. Without an active editor it compares two files.
    /// </summary>
    [RelayCommand]
    private Task CompareWithFileAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument?.State is not { } active) { await PickTwoFilesAndCompareAsync(); return; }
        if (Documents.Any(document => document.State != active)) { Palette.OpenCommands("> " + ComparePalettePrefix); return; }
        await BrowseToCompareWithAsync(active);
    });

    /// <summary>The clipboard on the left, the active editor's text on the right.</summary>
    [RelayCommand]
    private Task CompareWithClipboardAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument?.State is not { } active) { Status = "Open a file to compare it with the clipboard"; return; }
        if (_clipboard.TryGetText() is not { } text) { Status = "The clipboard holds no text to compare. Copy some text and try again."; return; }
        await OpenComparisonAsync(CompareSide.Clipboard(text), CompareSide.Editor(active));
    });

    /// <summary>
    /// The file as saved on the left, the editor with its unsaved edits on the right. Enabled only while the active editor has
    /// unsaved edits. Made on first use, as the menu binds it, so following the active editor costs nothing before that.
    /// </summary>
    public IAsyncRelayCommand CompareWithSavedVersionCommand => _compareWithSavedVersion ??= CreateCompareWithSavedVersion();

    private AsyncRelayCommand CreateCompareWithSavedVersion()
    {
        var command = new AsyncRelayCommand(() => GuardAsync(async () =>
        {
            if (ActiveDocument?.State is not { IsDirty: true } active) { Status = "The file has no unsaved changes to compare"; return; }
            await OpenComparisonAsync(CompareSide.SavedVersion(active.Path), CompareSide.Editor(active));
        }), () => ActiveDocument?.State.IsDirty == true);
        PropertyChanged += FollowActiveForCompare;
        FollowActiveForCompare(this, new PropertyChangedEventArgs(nameof(ActiveDocument)));
        return command;
    }

    private void FollowActiveForCompare(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ActiveDocument) || ReferenceEquals(_compareFollowed, ActiveDocument)) return;
        if (_compareFollowed is not null) _compareFollowed.State.PropertyChanged -= ActiveDirtyChanged;
        _compareFollowed = ActiveDocument;
        if (_compareFollowed is not null) _compareFollowed.State.PropertyChanged += ActiveDirtyChanged;
        UpdateCompareWithSavedVersion();
    }

    // Raised with every keystroke; the menu hears about it only when the answer changes.
    private void ActiveDirtyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentState.IsDirty)) UpdateCompareWithSavedVersion();
    }

    private void UpdateCompareWithSavedVersion()
    {
        var enabled = ActiveDocument?.State.IsDirty == true;
        if (enabled == _compareWithSavedEnabled) return;
        _compareWithSavedEnabled = enabled;
        _compareWithSavedVersion?.NotifyCanExecuteChanged();
    }

    /// <summary>Two files picked one after the other; the second picker starts in the first file's folder.</summary>
    [RelayCommand]
    private Task CompareTwoFilesAsync() => GuardAsync(PickTwoFilesAndCompareAsync);

    /// <summary>The two files selected in Solution Explorer, the one chosen first on the left.</summary>
    [RelayCommand]
    private Task CompareSelectedFilesAsync() => GuardAsync(async () =>
    {
        if (SelectedExplorerFiles is not [var first, var second])
        {
            Status = "Select two files in Solution Explorer to compare them";
            return;
        }
        await OpenComparisonAsync(CompareSide.File(first), CompareSide.File(second));
    });

    /// <summary>
    /// Compares two files.
    /// </summary>
    /// <param name="left">The file on the left.</param>
    /// <param name="right">The file on the right.</param>
    public Task CompareAsync(string left, string right) => OpenComparisonAsync(CompareSide.File(left), CompareSide.File(right));

    private async Task PickTwoFilesAndCompareAsync()
    {
        var start = ActiveDocument is { } active ? Path.GetDirectoryName(active.State.Path) : WorkspaceRoot is { Length: > 0 } root ? root : null;
        if (await _files.OpenFileAsync("Choose the first file to compare", CompareFileFilter, start) is not { } first) return;
        if (await _files.OpenFileAsync("Choose the file to compare it with", CompareFileFilter, Path.GetDirectoryName(first)) is not { } second) return;
        if (string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase))
        { Status = "Choose two different files to compare"; return; }
        await OpenComparisonAsync(CompareSide.File(first), CompareSide.File(second));
    }

    private async Task BrowseToCompareWithAsync(DocumentState active)
    {
        if (await _files.OpenFileAsync("Compare " + active.Name + " with", CompareFileFilter, Path.GetDirectoryName(active.Path)) is not { } path) return;
        await OpenComparisonAsync(CompareSide.Editor(active), CompareSide.File(path));
    }

    /// <summary>The palette entries behind "Compare with file…": the other open tabs first, then browsing for any file.</summary>
    private IEnumerable<PaletteEntry> CompareCommands()
    {
        if (ActiveDocument?.State is not { } active) yield break;
        foreach (var other in Documents.Select(document => document.State).Where(state => state != active))
            yield return new PaletteEntry(ComparePalettePrefix + other.Name, RelativeDirectory(other.Path),
                () => GuardAsync(() => OpenComparisonAsync(CompareSide.Editor(active), CompareSide.Editor(other))), "File", IconKind: FileIconKindConverter.KindFor(other.Path));
        yield return new PaletteEntry(ComparePalettePrefix + "browse for a file…", "Any file on disk, starting in " + active.Name + "'s folder",
            () => GuardAsync(() => BrowseToCompareWithAsync(active)), "File", Icon: "File");
    }

    /// <summary>
    /// Reads both sides, then shows the comparison. A side that cannot be compared (binary, too large, missing) is refused here
    /// with a message, and no window opens; declining a large file only says so on the status line.
    /// </summary>
    private async Task OpenComparisonAsync(CompareSide left, CompareSide right)
    {
        var session = new CompareSessionViewModel(this, _dispatcher, left, right);
        string? refusal;
        try { refusal = await session.LoadAsync(); }
        catch { session.Dispose(); throw; }
        if (refusal is not null)
        {
            var declined = session.Problem == CompareProblem.Large;
            session.Dispose();
            Status = declined ? "Not compared: " + refusal : refusal;
            if (!declined) await _dialogs.ShowErrorAsync("Cannot compare", refusal);
            return;
        }
        FollowDocumentsForComparisons();
        session.Closed += closed => Comparisons.Remove(closed);
        Comparisons.Add(session);
        Status = "Comparing " + session.Title;
        (ComparisonPresenter ?? (shown => CompareWindow.Show(shown, Theme)))(session);
    }

    /// <summary>A tab that closes leaves its comparisons on the file on disk, which they then follow instead.</summary>
    private void FollowDocumentsForComparisons()
    {
        if (_comparisonsFollowDocuments) return;
        _comparisonsFollowDocuments = true;
        Documents.CollectionChanged += (_, args) =>
        {
            if (Comparisons.Count == 0) return;
            var closed = args.Action == NotifyCollectionChangedAction.Reset
                ? Comparisons.SelectMany(session => new[] { session.Left.Document, session.Right.Document }).OfType<DocumentState>()
                    .Where(state => Documents.All(document => document.State != state)).Distinct().ToList()
                : args.OldItems?.OfType<EditorViewModel>().Select(document => document.State).Where(state => Documents.All(document => document.State != state)).ToList() ?? [];
            foreach (var state in closed)
                foreach (var session in Comparisons.ToList()) session.DocumentClosed(state);
        };
    }
}
