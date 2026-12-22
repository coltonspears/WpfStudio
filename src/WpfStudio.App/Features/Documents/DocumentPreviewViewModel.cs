using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Markdown;
using WpfStudio.Core.Text;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// The rendered view of an open text document: Markdown as a page, comma-separated values as a table. It follows the
/// editor's text, unsaved changes included, reading it in the background after a pause in typing and only while the view
/// is on screen.
/// </summary>
public sealed partial class DocumentPreviewViewModel : ObservableObject, IDisposable
{
    public const int MaximumRows = 100_000;
    /// <summary>The most a page is made of. Laying out more than this would hold up the window; it is some thousand paragraphs.</summary>
    public const int MaximumPieces = 12_000;
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(250);

    private readonly DocumentState _state;
    private readonly EditorPreferences _preferences;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<string> _report;
    private readonly SerialDebouncedWork _reading = new();
    private DelimitedTable? _table;
    private bool? _headerChoice;
    private long _readVersion = -1;
    private bool _disposed;

    private DocumentPreviewViewModel(DocumentState state, PreviewKind kind, EditorPreferences preferences, IUiDispatcher dispatcher, Action<string> report)
    {
        _state = state;
        _preferences = preferences;
        _dispatcher = dispatcher;
        _report = report;
        Kind = kind;
        Mode = kind == PreviewKind.Markdown ? preferences.MarkdownLayout : preferences.TableLayout;
        state.ContentChanged += ContentChanged;
        Read(TimeSpan.Zero);
    }

    /// <summary>The rendered view for a document, or null when its kind has none.</summary>
    public static DocumentPreviewViewModel? For(DocumentState state, EditorPreferences preferences, IUiDispatcher dispatcher, Action<string> report) =>
        FileTypes.For(state.Path).Preview is not PreviewKind.None and var kind ? new(state, kind, preferences, dispatcher, report) : null;

    public PreviewKind Kind { get; }
    public string DocumentPath => _state.Path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPreview), nameof(Choice))]
    public partial DocumentLayout Mode { get; private set; }

    public bool ShowsPreview => Mode != DocumentLayout.Source;

    /// <summary>The mode as the user chooses it, which is also what the next file of this kind opens in.</summary>
    public DocumentLayout Choice
    {
        get => Mode;
        set
        {
            Mode = value;
            if (Kind == PreviewKind.Markdown) _preferences.MarkdownLayout = value; else _preferences.TableLayout = value;
        }
    }

    /// <summary>The page, for Markdown; null until it was first read.</summary>
    [ObservableProperty]
    public partial MarkdownDocument? Markdown { get; private set; }

    /// <summary>The rows and columns, for comma-separated text; null until it was first read.</summary>
    [ObservableProperty]
    public partial TableContent? Table { get; private set; }

    /// <summary>What was read: the size of a table.</summary>
    [ObservableProperty]
    public partial string Details { get; private set; } = "";

    /// <summary>What is missing from the view or wrong with the file, or empty.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = "";

    /// <summary>The file has nothing in it to show.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>The table's first row names its columns. It follows a guess until someone says otherwise.</summary>
    public bool HasHeader
    {
        get => _headerChoice ?? _table?.HasHeader ?? false;
        set
        {
            if (value == HasHeader) return;
            _headerChoice = value;
            if (_table is { } table) Present(table, TableContent.Create(table, value));
            OnPropertyChanged();
        }
    }

    /// <summary>How far the page is scrolled while no view shows it: views are shared between tabs.</summary>
    public double ScrollOffset { get; set; }

    public event Action<string>? FileRequested;
    public event Action<string>? AddressRequested;
    public event Action<string>? AnchorRequested;
    /// <summary>Asks the editor to go to a line.</summary>
    public event Action<int>? LineRequested;

    /// <summary>Between the rendered view and the text, with one key.</summary>
    [RelayCommand]
    private void Toggle() => Choice = Mode == DocumentLayout.Preview ? DocumentLayout.Source : DocumentLayout.Preview;

    /// <summary>Something in the text is about to be shown, so the text has to be on screen. This is no choice of the user's to remember.</summary>
    public void RevealSource()
    {
        if (Mode == DocumentLayout.Preview) Mode = DocumentLayout.Split;
    }

    /// <summary>Goes to a line of the text.</summary>
    public void ShowLine(int line) => LineRequested?.Invoke(line);

    /// <summary>Follows a link in the page.</summary>
    public void Follow(string target)
    {
        var (kind, value) = MarkdownTarget.Resolve(_state.Path, target);
        if (kind == MarkdownTargetKind.Anchor) AnchorRequested?.Invoke(value);
        else if (kind == MarkdownTargetKind.Web) AddressRequested?.Invoke(value);
        else if (kind == MarkdownTargetKind.File)
        {
            // "README.md#usage" in README.md is a place on this page.
            if (string.Equals(value, _state.Path, StringComparison.OrdinalIgnoreCase))
            {
                if (target.IndexOf('#', StringComparison.Ordinal) is > 0 and var at) AnchorRequested?.Invoke(MarkdownTarget.Resolve(_state.Path, target[at..]).Value);
            }
            else if (File.Exists(value)) FileRequested?.Invoke(value);
            else _report(Directory.Exists(value) ? $"The link leads to a folder: {value}" : $"The linked file does not exist: {value}");
        }
    }

    partial void OnModeChanged(DocumentLayout value) => Read(TimeSpan.Zero);

    private void ContentChanged(object? sender, EventArgs args) => Read(TypingPause);

    private void Read(TimeSpan delay)
    {
        // Nobody sees it. It catches up when the view is opened.
        if (_disposed || !ShowsPreview || _readVersion == _state.Version)
        {
            _reading.Cancel();
            return;
        }
        var (text, version) = (_state.Content, _state.Version);
        _reading.ScheduleBackgroundAsync(delay, async token =>
        {
            Action show;
            if (Kind == PreviewKind.Markdown)
            {
                var whole = MarkdownDocument.Parse(text, token);
                var page = whole.Take(MaximumPieces);
                show = () =>
                {
                    Markdown = page;
                    IsEmpty = page.Blocks.Count == 0;
                    Note = ReferenceEquals(page, whole) ? "" : "This document is too long to show in full. The rest of it is only in the source.";
                };
            }
            else
            {
                // The extension says which separator a .tsv has. A .csv often has another one than its name promises.
                var table = DelimitedText.Parse(text, Path.GetExtension(_state.Path).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : null, MaximumRows, token);
                var header = _headerChoice ?? table.HasHeader;
                var content = TableContent.Create(table, header);
                show = () =>
                {
                    _table = table;
                    Present(table, header == HasHeader ? content : TableContent.Create(table, HasHeader));
                    OnPropertyChanged(nameof(HasHeader));
                };
            }
            await _dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || _disposed) return;
                _readVersion = version;
                show();
            }, token);
        }).Forget(fault => _report("The preview could not be shown: " + fault.Message));
    }

    private void Present(DelimitedTable table, TableContent content)
    {
        Table = content;
        IsEmpty = table.Rows.Count == 0;
        Details = IsEmpty ? "" : $"{Count(content.Rows.Count, "row")} × {Count(table.ColumnCount, "column")}" + table.Delimiter switch { ';' => ", separated by semicolons", '\t' => ", separated by tabs", '|' => ", separated by bars", _ => "" };
        Note = string.Join(" ", new[]
        {
            table.IsCut ? $"Only the first {MaximumRows:N0} rows are shown." : "",
            table.ColumnCount > content.Columns.Count ? $"Only the first {content.Columns.Count:N0} columns are shown." : "",
            table.HasUnclosedQuote ? $"A quote in the row that starts on line {table.Rows[^1].Line:N0} is never closed, so everything after it is one value." : ""
        }.Where(note => note.Length > 0));
        static string Count(int count, string name) => count == 1 ? $"1 {name}" : $"{count:N0} {name}s";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _state.ContentChanged -= ContentChanged;
        _reading.Dispose();
    }
}
