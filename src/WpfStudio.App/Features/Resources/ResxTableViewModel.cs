using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Text;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.Features.Resources;

/// <summary>A culture the Add language list offers: its name and how it is called in English.</summary>
public sealed record ResxCultureChoice(string Name, string DisplayName)
{
    public override string ToString() => Name;
}

/// <summary>A culture's text in the larger editor of one resource.</summary>
public sealed partial class ResxDraft(string culture, string header, string text) : ObservableObject
{
    public string Culture { get; } = culture;
    public string Header { get; } = header;
    public string Original { get; } = text;

    [ObservableProperty]
    public partial string Text { get; set; } = text;
}

/// <summary>
/// The table over a .resx family: one row per resource with its neutral value, one column per culture file and the comment.
/// Every change is a splice of the text of the file it belongs to, made in that file's document, so undo, Save, Save all,
/// automatic saving, external-change detection and the change margin treat it like typing. Culture files that are not open
/// yet are opened in tabs that are not switched to, because only open documents are saved by Save all.
/// </summary>
public sealed partial class ResxTableViewModel : ObservableObject, IDisposable
{
    private const string FileOrder = "File order";
    private const string ByName = "Name";
    private readonly IResxTableHost _host;
    private readonly string _path;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SerialDebouncedWork _refresh;
    private readonly SemaphoreSlim _editGate = new(1, 1);
    private readonly Dictionary<string, ResxRowViewModel> _rowsByName = new(StringComparer.Ordinal);
    private readonly List<ResxRowViewModel> _rows = [];
    private readonly HashSet<DocumentState> _watched = [];
    private readonly Stack<ResxTableEdit> _undo = new();
    private readonly Stack<ResxTableEdit> _redo = new();
    private ResxFile? _neutral;
    private string _openPaths = "";
    private bool _stale = true;
    private bool _rediscover = true;
    private bool _disposed;

    private sealed record ResxTableEdit(string Description, IReadOnlyList<(DocumentState Document, string Before, string After)> Changes);

    public ResxTableViewModel(IResxTableHost host, string path)
    {
        _host = host;
        _path = Path.GetFullPath(path);
        _refresh = new(_lifetime.Token);
        Family = ResxFamily.Discover(_path, []);
        _host.DocumentsChanged += OnDocumentsChanged;
    }

    public ResxFamily Family { get; private set; }
    public ObservableCollection<ResxColumn> Columns { get; } = [];
    /// <summary>The rows the filter lets through, in the chosen order; replaced in one notification.</summary>
    public BulkObservableCollection<ResxRowViewModel> Rows { get; } = [];
    public IReadOnlyList<string> SortOrders { get; } = [FileOrder, ByName];

    [ObservableProperty]
    public partial string SortOrder { get; set; } = FileOrder;

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial bool MissingOnly { get; set; }

    partial void OnSortOrderChanged(string value) => ApplyView();
    partial void OnFilterChanged(string value) => ApplyView();
    partial void OnMissingOnlyChanged(bool value) => ApplyView();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameKeyCommand), nameof(DuplicateKeyCommand), nameof(DeleteKeyCommand))]
    public partial ResxRowViewModel? SelectedRow { get; set; }

    /// <summary>"12 of 40 resources", or why the table cannot show the files.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>A file of the family that cannot be read, and what to do about it; empty when all can.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    public partial ResxClassInfo? ClassInfo { get; private set; }

    public string ClassSummary => ClassInfo?.Summary ?? "Strongly typed class: looking…";
    public bool HasClass => ClassInfo?.HasClass == true;
    /// <summary>A class can be created when there is none, no hand-written file is in its way and a project gives it a namespace.</summary>
    public bool CanCreateClass => ClassInfo is { HasClass: false, DesignerExists: false, Project: not null };

    [ObservableProperty]
    public partial bool CreatePublicClass { get; set; }

    partial void OnClassInfoChanged(ResxClassInfo? value)
    {
        OnPropertyChanged(nameof(ClassSummary));
        OnPropertyChanged(nameof(HasClass));
        OnPropertyChanged(nameof(CanCreateClass));
        CreateClassCommand.NotifyCanExecuteChanged();
    }

    /// <summary>True while the table is shown; a hidden table only notes that it must read the files again.</summary>
    public bool IsActive
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value && _stale) ScheduleRefresh(TimeSpan.Zero);
        }
    }

    // ------------------------------------------------------------------ Reading
    /// <summary>Reads the family's files again now; the table also does this by itself after any of them changes.</summary>
    [RelayCommand]
    public Task RefreshAsync()
    {
        _rediscover = true;
        return RefreshCoreAsync(_lifetime.Token);
    }

    private void ScheduleRefresh(TimeSpan delay, bool rediscover = false)
    {
        _rediscover |= rediscover;
        if (_disposed) return;
        if (!IsActive)
        {
            _stale = true;
            return;
        }
        _refresh.RunAsync(delay, RefreshCoreAsync).Forget(_host.ReportFault);
    }

    private sealed record Snapshot(ResxFamily Family, bool Rediscover, IReadOnlyDictionary<string, string> OpenTexts, IReadOnlyList<string> OpenPaths);

    private async Task RefreshCoreAsync(CancellationToken token)
    {
        Snapshot? snapshot = null;
        await _host.Dispatcher.InvokeAsync(() => snapshot = TakeSnapshot(), token);
        if (snapshot is null) return;
        var (family, files, info) = await Task.Run(async () =>
        {
            var family = snapshot.Family;
            if (snapshot.Rediscover)
            {
                var directory = Path.GetDirectoryName(_path) ?? "";
                var baseName = Path.GetFileNameWithoutExtension(ResxFamily.Split(_path).NeutralPath);
                IEnumerable<string> onDisk = [];
                try
                {
                    if (Directory.Exists(directory)) onDisk = Directory.EnumerateFiles(directory, baseName + ".*.resx").ToArray();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                family = ResxFamily.Discover(_path, onDisk.Concat(snapshot.OpenPaths.Where(path => string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase));
            }
            var files = new List<(ResxCultureFile File, ResxFile? Parsed, string? Error)>();
            foreach (var file in family.Files)
            {
                token.ThrowIfCancellationRequested();
                string? text = snapshot.OpenTexts.TryGetValue(file.Path, out var open) ? open : await ReadDiskAsync(file.Path, token);
                if (text is null)
                {
                    files.Add((file, null, file.IsNeutral ? $"{Path.GetFileName(file.Path)} is missing: the table needs the neutral file the cultures fall back to." : null));
                    continue;
                }
                files.Add(ResxFile.TryParse(text, out var error) is { } parsed ? (file, parsed, null) : (file, null, $"{Path.GetFileName(file.Path)}: {error} Fix it in the XML view."));
            }
            var info = snapshot.Rediscover ? await _host.DescribeClassAsync(family.NeutralPath, token) : null;
            return (family, files, info);
        }, token);
        await _host.Dispatcher.InvokeAsync(() =>
        {
            if (!token.IsCancellationRequested && !_disposed) Apply(family, files, info);
        }, token);
    }

    private Snapshot TakeSnapshot()
    {
        _stale = false;
        var rediscover = _rediscover;
        _rediscover = false;
        var directory = Path.GetDirectoryName(_path) ?? "";
        var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var paths = _host.OpenDocumentPaths.Where(path => path.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var path in paths.Append(_path).Concat(Family.Files.Select(file => file.Path)))
            if (string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase) && _host.FindDocument(path) is { } document)
                open[document.Path] = document.Content;
        return new(Family, rediscover, open, paths);
    }

    private static async Task<string?> ReadDiskAsync(string path, CancellationToken token)
    {
        try
        {
            return File.Exists(path) ? TextEncoding.Decode(await File.ReadAllBytesAsync(path, token)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Apply(ResxFamily family, IReadOnlyList<(ResxCultureFile File, ResxFile? Parsed, string? Error)> files, ResxClassInfo? info)
    {
        Family = family;
        if (info is not null) ClassInfo = info;
        _neutral = files.FirstOrDefault(file => file.File.IsNeutral).Parsed;
        var columns = family.Cultures.Select(culture => new ResxColumn(culture.Culture, culture.DisplayName, culture.Path)).ToArray();
        bool columnsChanged = !columns.SequenceEqual(Columns);
        if (columnsChanged)
        {
            Columns.Clear();
            foreach (var column in columns) Columns.Add(column);
            _rowsByName.Clear();
            _rows.Clear();
        }
        var built = ResxTable.Build(_neutral, files.Where(file => !file.File.IsNeutral).Select(file => (file.File.Culture, file.Parsed)).ToArray());
        var keep = new HashSet<string>(StringComparer.Ordinal);
        _rows.Clear();
        foreach (var row in built)
        {
            keep.Add(row.Name);
            if (_rowsByName.TryGetValue(row.Name, out var existing)) existing.Update(row);
            else _rowsByName[row.Name] = existing = new ResxRowViewModel(this, row, Columns);
            _rows.Add(existing);
        }
        foreach (var gone in _rowsByName.Keys.Where(name => !keep.Contains(name)).ToArray()) _rowsByName.Remove(gone);
        Problem = string.Join(Environment.NewLine, files.Select(file => file.Error).OfType<string>());
        Watch(family);
        ApplyView();
    }

    private void ApplyView()
    {
        IEnumerable<ResxRowViewModel> visible = _rows.Where(row => ResxTable.Matches(row.Row, Filter.Trim(), MissingOnly));
        if (SortOrder == ByName) visible = visible.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase);
        var list = visible.ToArray();
        var selected = SelectedRow;
        if (!list.SequenceEqual(Rows)) Rows.ReplaceAll(list);
        if (selected is not null && Rows.Contains(selected)) SelectedRow = selected;
        int missing = _rows.Count(row => row.IsMissingTranslation);
        Summary = (list.Length == _rows.Count ? $"{_rows.Count} resource{(_rows.Count == 1 ? "" : "s")}" : $"{list.Length} of {_rows.Count} resources")
            + (Columns.Count == 0 ? "" : missing == 0 ? " · all translated" : $" · {missing} missing a translation");
    }

    private void Watch(ResxFamily family)
    {
        var current = family.Files.Select(file => _host.FindDocument(file.Path)).OfType<DocumentState>().ToHashSet();
        foreach (var document in _watched.Where(document => !current.Contains(document)).ToArray())
        {
            document.ContentChanged -= OnFileChanged;
            _watched.Remove(document);
        }
        foreach (var document in current.Where(_watched.Add)) document.ContentChanged += OnFileChanged;
    }

    private void OnFileChanged(object? sender, EventArgs args) => ScheduleRefresh(TimeSpan.FromMilliseconds(250));

    private void OnDocumentsChanged()
    {
        // The active tab changing raises this too; only a different set of open files can change where texts come from.
        var paths = string.Join("|", _host.OpenDocumentPaths);
        if (paths == _openPaths) return;
        _openPaths = paths;
        ScheduleRefresh(TimeSpan.FromMilliseconds(100), rediscover: true);
    }

    // ------------------------------------------------------------------ Editing
    // A refused edit shows the stored text again, so the row never shows a value the file does not hold.
    internal void RequestValue(ResxRowViewModel row, string culture, string value) =>
        _host.GuardAsync(async () =>
        {
            if (!await SetValueAsync(row.Name, culture, value)) row.Revert();
        }).Forget(_host.ReportFault);

    internal void RequestComment(ResxRowViewModel row, string comment) =>
        _host.GuardAsync(async () =>
        {
            if (!await SetCommentAsync(row.Name, comment)) row.Revert();
        }).Forget(_host.ReportFault);

    /// <summary>
    /// Sets a value. A culture value that is emptied is removed from its file, so that culture shows the neutral text again;
    /// a name only cultures had is added to the neutral file.
    /// </summary>
    public Task<bool> SetValueAsync(string name, string culture, string value)
    {
        if (culture.Length == 0)
            return EditAsync($"Changed {name}", [(Family.NeutralPath, file => file.Find(name) is { IsString: true } entry && SameText(entry.Value, value) ? file.Text : ResxEdits.SetValue(file, name, ResxEdits.NormalizeNewLines(value)))]);
        var path = Family.PathFor(culture);
        return EditAsync($"Changed {name} ({culture})", [(path, file => value.Length == 0
            ? file.Find(name) is null ? file.Text : ResxEdits.Remove(file, name)
            : file.Find(name) is { } entry && SameText(entry.Value, value) ? file.Text : ResxEdits.SetValue(file, name, ResxEdits.NormalizeNewLines(value)))]);
    }

    /// <summary>
    /// True when typed text is the value already in the file, line breaks compared alike: a text box gives Enter as CRLF, and a
    /// value whose carriage returns are written as <c>&amp;#xD;</c> must not lose them because it was shown and not changed.
    /// </summary>
    private static bool SameText(string current, string typed) => ResxEdits.NormalizeNewLines(current) == ResxEdits.NormalizeNewLines(typed);

    /// <summary>Sets the comment, which belongs to the neutral file as in Visual Studio's editor.</summary>
    public Task<bool> SetCommentAsync(string name, string comment) =>
        EditAsync($"Changed the comment of {name}", [(Family.NeutralPath, file => file.Find(name) is { } entry && !SameText(entry.Comment, comment) ? ResxEdits.SetComment(file, name, ResxEdits.NormalizeNewLines(comment)) : file.Text)]);

    /// <summary>
    /// Changes the files' texts as one step the table can undo: opens each first, then reads and edits them all without
    /// pausing, so no file changes between the check and the write.
    /// </summary>
    private async Task<bool> EditAsync(string description, IReadOnlyList<(string Path, Func<ResxFile, string> Edit)> edits)
    {
        if (_disposed) return false;
        await _editGate.WaitAsync(_lifetime.Token);
        try
        {
            var documents = new List<DocumentState>();
            foreach (var (path, _) in edits) documents.Add(_host.FindDocument(path) ?? await _host.OpenForEditingAsync(path));
            var changes = new List<(DocumentState Document, string Before, string After)>();
            for (int i = 0; i < edits.Count; i++)
            {
                var document = documents[i];
                if (!ReferenceEquals(_host.FindDocument(document.Path), document))
                {
                    _host.ReportStatus($"{document.Name} was closed while the edit waited. Try again.");
                    return false;
                }
                if (ResxFile.TryParse(document.Content, out var error) is not { } file)
                {
                    _host.ReportStatus($"{document.Name} cannot be edited in the table: {error} Fix it in the XML view.");
                    return false;
                }
                string after;
                try
                {
                    after = edits[i].Edit(file);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    _host.ReportStatus(ex.Message);
                    return false;
                }
                if (after != document.Content) changes.Add((document, document.Content, after));
            }
            if (changes.Count == 0) return true;
            foreach (var (document, _, after) in changes) document.Content = after;
            _undo.Push(new(description, changes));
            _redo.Clear();
            NotifyHistory();
            _host.ReportStatus(description + (changes.Count > 1 ? $" in {changes.Count} files" : "") + ". Save to keep it.");
            ScheduleRefresh(TimeSpan.Zero);
            return true;
        }
        finally
        {
            _editGate.Release();
        }
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private void NotifyHistory()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    /// <summary>Takes back the table's last change, as long as the files still read as that change left them.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Step(_undo, _redo, undo: true);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Step(_redo, _undo, undo: false);

    private void Step(Stack<ResxTableEdit> from, Stack<ResxTableEdit> to, bool undo)
    {
        if (!from.TryPeek(out var step)) return;
        foreach (var (document, before, after) in step.Changes)
            if (!ReferenceEquals(_host.FindDocument(document.Path), document) || document.Content != (undo ? after : before))
            {
                _host.ReportStatus($"{document.Name} changed after \"{step.Description}\". Undo it in the file's XML view instead.");
                from.Clear();
                NotifyHistory();
                return;
            }
        foreach (var (document, before, after) in step.Changes) document.Content = undo ? before : after;
        from.Pop();
        to.Push(step);
        NotifyHistory();
        _host.ReportStatus((undo ? "Undid: " : "Redid: ") + step.Description);
        ScheduleRefresh(TimeSpan.Zero);
    }

    // ------------------------------------------------------------------ Keys
    /// <summary>True while the box for a new name, or a row's new name, is open.</summary>
    [ObservableProperty]
    public partial bool IsKeyFormOpen { get; private set; }

    [ObservableProperty]
    public partial string KeyFormTitle { get; private set; } = "Add a resource";

    [ObservableProperty]
    public partial string KeyName { get; set; } = "";

    [ObservableProperty]
    public partial string KeyValue { get; set; } = "";

    [ObservableProperty]
    public partial string KeyComment { get; set; } = "";

    /// <summary>Why the typed name cannot be used, shown under the box as it is typed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptKeyCommand))]
    public partial string KeyError { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    private string? _renaming;
    partial void OnKeyNameChanged(string value) => ValidateKey();

    private IEnumerable<string> AllNames => _rows.Select(row => row.Name);

    private void ValidateKey() => KeyError = IsKeyFormOpen ? ResxNames.Validate(KeyName, AllNames, HasClass, _renaming) ?? "" : "";

    [RelayCommand]
    private void AddKey()
    {
        _renaming = null;
        IsRenaming = false;
        KeyFormTitle = "Add a resource";
        KeyValue = "";
        KeyComment = "";
        IsKeyFormOpen = true;
        KeyName = ResxNames.Suggest("New string", AllNames);
        ValidateKey();
    }

    private bool HasSelection => SelectedRow is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RenameKey()
    {
        if (SelectedRow is not { } row) return;
        _renaming = row.Name;
        IsRenaming = true;
        KeyFormTitle = $"Rename {row.Name}";
        IsKeyFormOpen = true;
        KeyName = row.Name;
        ValidateKey();
    }

    [RelayCommand]
    private void CancelKey()
    {
        IsKeyFormOpen = false;
        _renaming = null;
        KeyError = "";
    }

    private bool CanAcceptKey() => KeyError.Length == 0;

    [RelayCommand(CanExecute = nameof(CanAcceptKey))]
    private async Task AcceptKeyAsync()
    {
        ValidateKey();
        if (KeyError.Length != 0) return;
        var name = KeyName;
        if (_renaming is { } old)
        {
            if (old == name)
            {
                CancelKey();
                return;
            }
            CancelKey();
            await RenameAsync(old, name);
            return;
        }
        var value = KeyValue;
        var comment = KeyComment;
        CancelKey();
        if (await EditAsync($"Added {name}", [(Family.NeutralPath, file => ResxEdits.Add(file, name, ResxEdits.NormalizeNewLines(value), ResxEdits.NormalizeNewLines(comment)))]))
            SelectWhenRead(name);
    }

    /// <summary>
    /// Renames a resource in every file of the family. With a generated class, the language service can first rename the
    /// property and its uses in C#, after its own review.
    /// </summary>
    public async Task<bool> RenameAsync(string name, string newName)
    {
        if (ResxNames.Validate(newName, AllNames, HasClass, name) is { } reason)
        {
            _host.ReportStatus(reason);
            return false;
        }
        if (ClassInfo is { HasClass: true, DesignerExists: true } info && ResxClassGenerator.PropertyName(name) is { } property
            && await _host.Dialogs.ConfirmAsync("Rename uses in C#", $"Rename {info.Options!.ClassName}.{property} in C# code too? The language service renames the generated property and every C# use, after you review the change. {{x:Static}} uses in XAML are not renamed."))
            await _host.RenameGeneratedPropertyAsync(info, property, newName);
        var files = FilesWith(name);
        bool done = await EditAsync($"Renamed {name} to {newName}", files.Select(path => (path, (Func<ResxFile, string>)(file => ResxEdits.Rename(file, name, newName)))).ToArray());
        if (done) SelectWhenRead(newName);
        return done;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task DuplicateKeyAsync()
    {
        if (SelectedRow is not { } row) return Task.CompletedTask;
        var copy = ResxNames.CopyName(row.Name, AllNames);
        return DuplicateCoreAsync(row.Name, copy);
    }

    private async Task DuplicateCoreAsync(string name, string copy)
    {
        if (await EditAsync($"Copied {name} to {copy}", FilesWith(name).Select(path => (path, (Func<ResxFile, string>)(file => ResxEdits.Duplicate(file, name, copy)))).ToArray()))
            SelectWhenRead(copy);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task DeleteKeyAsync() => SelectedRow is { } row ? DeleteAsync(row.Name) : Task.CompletedTask;

    /// <summary>Deletes a resource from every file of the family; Undo in the table brings it back.</summary>
    public Task<bool> DeleteAsync(string name) =>
        EditAsync($"Deleted {name}", FilesWith(name).Select(path => (path, (Func<ResxFile, string>)(file => ResxEdits.Remove(file, name)))).ToArray());

    /// <summary>The files of the family that have an entry named <paramref name="name"/>, as last read.</summary>
    private IReadOnlyList<string> FilesWith(string name)
    {
        var files = new List<string>();
        if (_neutral?.Find(name) is not null) files.Add(Family.NeutralPath);
        if (_rowsByName.TryGetValue(name, out var row))
            foreach (var column in Columns) if (row.Row.Translations.GetValueOrDefault(column.Culture) is not null) files.Add(column.Path);
        return files;
    }

    private string? _selectAfterRead;

    private void SelectWhenRead(string name)
    {
        _selectAfterRead = name;
        if (_rowsByName.TryGetValue(name, out var row) && Rows.Contains(row))
        {
            SelectedRow = row;
            _selectAfterRead = null;
        }
    }

    partial void OnSummaryChanged(string value)
    {
        if (_selectAfterRead is { } name && _rowsByName.TryGetValue(name, out var row) && Rows.Contains(row))
        {
            SelectedRow = row;
            _selectAfterRead = null;
        }
    }

    // ------------------------------------------------------------------ Larger editor
    [ObservableProperty]
    public partial ResxRowViewModel? ExpandedRow { get; private set; }

    [ObservableProperty]
    public partial string ExpandedValue { get; set; } = "";

    [ObservableProperty]
    public partial string ExpandedComment { get; set; } = "";

    public ObservableCollection<ResxDraft> ExpandedDrafts { get; } = [];

    /// <summary>Opens the larger editor of a row (Alt+Enter), for values that span lines.</summary>
    [RelayCommand]
    private void ExpandRow(ResxRowViewModel? row)
    {
        row ??= SelectedRow;
        if (row is null) return;
        if (!row.IsString)
        {
            _host.ReportStatus($"{row.Name} is {row.TypeLabel}; edit it in the XML view.");
            return;
        }
        SelectedRow = row;
        ExpandedRow = row;
        ExpandedValue = row.NeutralValue.Replace("\n", Environment.NewLine);
        ExpandedComment = row.Comment.Replace("\n", Environment.NewLine);
        ExpandedDrafts.Clear();
        foreach (var (column, cell) in Columns.Zip(row.Cells)) ExpandedDrafts.Add(new(column.Culture, column.Header, cell.Value.Replace("\n", Environment.NewLine)));
    }

    [RelayCommand]
    private void CloseExpanded()
    {
        ExpandedRow = null;
        ExpandedDrafts.Clear();
    }

    /// <summary>Writes the larger editor's texts, every file in one step.</summary>
    [RelayCommand]
    private async Task ApplyExpandedAsync()
    {
        if (ExpandedRow is not { } row) return;
        var name = row.Name;
        var value = ResxEdits.NormalizeNewLines(ExpandedValue);
        var comment = ResxEdits.NormalizeNewLines(ExpandedComment);
        var edits = new List<(string, Func<ResxFile, string>)>
        {
            (Family.NeutralPath, file =>
            {
                // A name only cultures have stays out of the neutral file until it is given a value there.
                if (file.Find(name) is null && value.Length == 0 && comment.Length == 0) return file.Text;
                var text = file.Find(name) is { } entry && SameText(entry.Value, value) ? file.Text : ResxEdits.SetValue(file, name, value);
                var updated = ResxFile.Parse(text);
                return SameText(updated.Find(name)!.Comment, comment) ? text : ResxEdits.SetComment(updated, name, comment);
            })
        };
        foreach (var draft in ExpandedDrafts.Where(draft => ResxEdits.NormalizeNewLines(draft.Text) != ResxEdits.NormalizeNewLines(draft.Original)))
        {
            var text = ResxEdits.NormalizeNewLines(draft.Text);
            edits.Add((Family.PathFor(draft.Culture), file => text.Length == 0 ? file.Find(name) is null ? file.Text : ResxEdits.Remove(file, name) : ResxEdits.SetValue(file, name, text)));
        }
        if (await EditAsync($"Changed {name}", edits)) CloseExpanded();
    }

    // ------------------------------------------------------------------ Languages
    [ObservableProperty]
    public partial bool IsLanguageFormOpen { get; private set; }

    /// <summary>The culture to add, typed or picked; the list offers every culture .NET knows with its English name.</summary>
    [ObservableProperty]
    public partial string NewLanguage { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptLanguageCommand))]
    public partial string LanguageError { get; private set; } = "";

    partial void OnNewLanguageChanged(string value) => LanguageError = LanguageProblem(value) ?? "";
    public IReadOnlyList<ResxCultureChoice> LanguageChoices => field ??= ResxCultures.Known.Select(culture => new ResxCultureChoice(culture.Name, $"{culture.Name} · {culture.EnglishName}")).ToArray();

    private string? LanguageProblem(string name)
    {
        name = name.Trim();
        int separator = name.IndexOf(' ');
        if (separator > 0) name = name[..separator];
        if (name.Length == 0) return "Choose or type a culture, such as fr or de-DE.";
        if (!ResxCultures.IsCulture(name)) return $"{name} is not a culture .NET knows.";
        var culture = ResxCultures.Normalize(name);
        if (Family.Cultures.Any(file => file.Culture.Equals(culture, StringComparison.OrdinalIgnoreCase))) return $"{ResxCultures.DisplayName(culture)} is already a column.";
        if (File.Exists(Family.PathFor(culture)) || _host.FindDocument(Family.PathFor(culture)) is not null) return $"{Path.GetFileName(Family.PathFor(culture))} already exists.";
        return null;
    }

    [RelayCommand]
    private void AddLanguage()
    {
        IsLanguageFormOpen = true;
        NewLanguage = "";
        LanguageError = "";
    }

    [RelayCommand]
    private void CancelLanguage()
    {
        IsLanguageFormOpen = false;
        LanguageError = "";
    }

    private bool CanAcceptLanguage() => LanguageError.Length == 0;

    /// <summary>Creates the culture's file as a new, unsaved document with the neutral file's header and no entries.</summary>
    [RelayCommand(CanExecute = nameof(CanAcceptLanguage))]
    private async Task AcceptLanguageAsync()
    {
        if (LanguageProblem(NewLanguage) is { } problem)
        {
            LanguageError = problem;
            return;
        }
        var name = NewLanguage.Trim();
        if (name.IndexOf(' ') is > 0 and var space) name = name[..space];
        var culture = ResxCultures.Normalize(name);
        var neutral = _host.FindDocument(Family.NeutralPath)?.Content ?? await ReadDiskAsync(Family.NeutralPath, _lifetime.Token);
        string? error = "it is missing.";
        if (neutral is null || ResxFile.TryParse(neutral, out error) is not { } parsed)
        {
            LanguageError = $"The neutral file cannot be read: {error}";
            return;
        }
        var path = Family.PathFor(culture);
        _host.CreateDocument(path, ResxEdits.EmptyCopy(parsed));
        IsLanguageFormOpen = false;
        _host.ReportStatus($"Added {ResxCultures.DisplayName(culture)} as {Path.GetFileName(path)}. Save it to keep it.");
        _rediscover = true;
        await RefreshCoreAsync(_lifetime.Token);
    }

    [RelayCommand]
    private async Task RemoveLanguageAsync(ResxColumn? column)
    {
        if (column is null) return;
        await _host.RemoveLanguageAsync(new ResxCultureFile(column.Culture, column.Path));
        _rediscover = true;
        ScheduleRefresh(TimeSpan.Zero);
    }

    // ------------------------------------------------------------------ Strongly typed class
    [RelayCommand(CanExecute = nameof(CanCreateClass))]
    private async Task CreateClassAsync()
    {
        await _host.CreateClassAsync(Family.NeutralPath, CreatePublicClass);
        _rediscover = true;
        ScheduleRefresh(TimeSpan.FromMilliseconds(100));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.DocumentsChanged -= OnDocumentsChanged;
        foreach (var document in _watched) document.ContentChanged -= OnFileChanged;
        _watched.Clear();
        _lifetime.Cancel();
        _refresh.Dispose();
        _lifetime.Dispose();
    }
}
