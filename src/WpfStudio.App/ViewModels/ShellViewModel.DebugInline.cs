using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Debugging;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugInline;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Inline values while debugging: when the debugger stops and the selected frame's file is open, that editor shows each variable's
/// value after the lines of the stopped member that use it. The values are read once per stop and frame, off the UI thread, and
/// turned into a line-to-note map the editor only reads while drawing. Nothing runs while the debugger is not stopped.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The most variables read from a frame, and the most members of its <c>this</c>.</summary>
    internal const int DebugInlineMaxLocals = 200, DebugInlineMaxMembers = 100;
    /// <summary>How long typing in the stopped file pauses before its notes are worked out again for the new text.</summary>
    private static readonly TimeSpan DebugInlineEditDelay = TimeSpan.FromMilliseconds(300);
    private DebugInlineToggles? _debugInline;
    private readonly DebugInlineHistory _debugInlineHistory = new();
    private CancellationTokenSource? _debugInlineWork;
    // The frame whose notes are shown or being worked out, the editor that shows them, and the values they were made from.
    private DebugFrame? _debugInlineFrame;
    private EditorViewModel? _debugInlineDocument;
    private (DebugFrame Frame, DebugInlineFrameValues Values, IReadOnlyDictionary<string, string> Pinned)? _debugInlineRead;
    // The frame that was selected when the program last ran on. It stays selected until the next stop's frames are listed, and
    // its id means nothing at that stop, so it is not read again.
    private DebugFrame? _debugInlineRanFrom;

    /// <summary>Reads a frame's values; the debugger's own reads unless a test supplies its program's state.</summary>
    internal Func<DebugFrame, CancellationToken, Task<DebugInlineFrameValues?>>? DebugInlineReader { get; set; }

    /// <summary>Evaluates pinned expressions in a frame; the debugger does unless a test supplies its program's state.</summary>
    internal Func<DebugFrame, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, string>?>>? PinnedReader { get; set; }

    /// <summary>
    /// The toggle, made on first use: the View menu binds it when the window loads, which also starts following the debugger, and
    /// its file is read then, in the background. Until it is read, values are shown.
    /// </summary>
    public DebugInlineToggles InlineDebugValues
    {
        get
        {
            if (_debugInline is not null) return _debugInline;
            _debugInline = new DebugInlineToggles(Path.Combine(_paths.DataDirectory, DebugInlineSettings.FileName), _lifetime.Token);
            _debugInline.PropertyChanged += (_, _) => DebugInlineChoiceChanged();
            Debugger.PinnedChanged += (_, _) => DebugInlineChoiceChanged();
            Debugger.PropertyChanged += DebuggerChangedForInline;
            Debugger.ValuesRefreshed += (_, _) => DebugInlineValuesRefreshed();
            Documents.CollectionChanged += DocumentsChangedForInline;
            _debugInline.LoadAsync().Forget(ReportBackgroundFault);
            RefreshDebugInline();
            return _debugInline;
        }
    }

    [RelayCommand]
    private void ToggleInlineDebugValues()
    {
        InlineDebugValues.ShowValues = !InlineDebugValues.ShowValues;
        Status = InlineDebugValues.ShowValues ? "Variables' values shown after the lines that use them while debugging" : "Inline values while debugging hidden";
    }

    private IEnumerable<PaletteEntry> DebugInlineCommands()
    {
        yield return Command("Debug", InlineDebugValues.ShowValues ? "Hide inline values while debugging" : "Show inline values while debugging", ToggleInlineDebugValuesCommand, icon: "Bug",
            detail: "Each variable's value after the lines of the stopped method that use it");
    }

    private void DebuggerChangedForInline(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DebuggerViewModel.IsStopped) && !Debugger.IsStopped) _debugInlineRanFrom = Debugger.SelectedFrame;
        if (e.PropertyName is nameof(DebuggerViewModel.IsStopped) or nameof(DebuggerViewModel.SelectedFrame)) RefreshDebugInline();
        else if (e.PropertyName == nameof(DebuggerViewModel.IsActive) && !Debugger.IsActive) _debugInlineHistory.Clear();
    }

    // The stopped frame's file is often opened just after the stop is reported; closing it takes its notes with it.
    private void DocumentsChangedForInline(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_debugInlineDocument is { } shown && !Documents.Contains(shown)) ClearDebugInline();
        if (_debugInlineDocument is null && Debugger.IsStopped) RefreshDebugInline();
    }

    /// <summary>What to show changed: the values of all variables, or the pinned expressions.</summary>
    private void DebugInlineChoiceChanged()
    {
        var shown = (_debugInlineFrame, _debugInlineDocument);
        RefreshDebugInline();
        // Notes that were shown and stay are made again; ones that begin now are on their way.
        if (shown == (_debugInlineFrame, _debugInlineDocument)) DebugInlineValuesRefreshed();
    }

    /// <summary>
    /// Starts the notes for the selected frame when the debugger is stopped, values are on or some are pinned in the frame's file,
    /// and that is open as C#; clears them otherwise. The same frame in the same editor is left as it is.
    /// </summary>
    private void RefreshDebugInline()
    {
        if (_disposed || _debugInline is not { } toggles) return;
        var frame = Debugger.SelectedFrame;
        if (ReferenceEquals(frame, _debugInlineRanFrom)) frame = null;
        var document = Debugger.IsStopped && frame is { Path.Length: > 0, Line: > 0 } ? DebugInlineDocumentFor(frame.Path) : null;
        if (document is not null && !toggles.ShowValues && Debugger.PinnedIn(document.State.Path).Count == 0) document = null;
        if (frame is null || document is null) { ClearDebugInline(); return; }
        // Each stop makes new frames, so the same frame object is the same stop.
        if (ReferenceEquals(frame, _debugInlineFrame) && ReferenceEquals(document, _debugInlineDocument)) return;
        ClearDebugInline();
        _debugInlineFrame = frame;
        _debugInlineDocument = document;
        document.State.ContentChanged += DebugInlineTextChanged;
        ShowDebugInlineAsync(document, frame, TimeSpan.Zero, RestartDebugInlineWork()).Forget(ReportBackgroundFault);
    }

    private EditorViewModel? DebugInlineDocumentFor(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        return Documents.FirstOrDefault(document => document.IsCSharp && string.Equals(document.State.Path, full, StringComparison.OrdinalIgnoreCase));
    }

    private CancellationToken RestartDebugInlineWork()
    {
        _debugInlineWork?.Cancel();
        _debugInlineWork?.Dispose();
        _debugInlineWork = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        return _debugInlineWork.Token;
    }

    /// <summary>
    /// The text changed under the notes, so their lines may have moved: they go at once and are worked out again from the values
    /// already read once typing pauses. This only happens while the debugger is stopped in this file.
    /// </summary>
    private void DebugInlineTextChanged(object? sender, EventArgs e)
    {
        if (_debugInlineDocument is not { } document || _debugInlineFrame is not { } frame) return;
        document.DebugInlineNotes = null;
        ShowDebugInlineAsync(document, frame, DebugInlineEditDelay, RestartDebugInlineWork()).Forget(ReportBackgroundFault);
    }

    /// <summary>
    /// The debugger read the selected frame's values again after the user changed one: the values read for the notes are
    /// dropped and read again, so the editor agrees with the Locals list. The notes shown stay until the new ones are ready.
    /// </summary>
    internal void DebugInlineValuesRefreshed()
    {
        if (_disposed || _debugInlineDocument is not { } document || _debugInlineFrame is not { } frame) return;
        _debugInlineRead = null;
        ShowDebugInlineAsync(document, frame, TimeSpan.Zero, RestartDebugInlineWork()).Forget(ReportBackgroundFault);
    }

    private void ClearDebugInline()
    {
        _debugInlineWork?.Cancel();
        _debugInlineWork?.Dispose();
        _debugInlineWork = null;
        _debugInlineFrame = null;
        _debugInlineRead = null;
        if (_debugInlineDocument is not { } document) return;
        document.State.ContentChanged -= DebugInlineTextChanged;
        document.DebugInlineNotes = null;
        _debugInlineDocument = null;
    }

    /// <summary>
    /// Reads the frame's values unless they were read for it already, works out the notes on a worker thread, and gives them to the
    /// editor if nothing moved on meanwhile: the debugger, the frame, or the text.
    /// </summary>
    private async Task ShowDebugInlineAsync(EditorViewModel document, DebugFrame frame, TimeSpan delay, CancellationToken token)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            DebugInlineFrameValues values;
            IReadOnlyDictionary<string, string> pinned;
            if (_debugInlineRead is { } known && ReferenceEquals(known.Frame, frame)) (values, pinned) = (known.Values, known.Pinned);
            else
            {
                DebugInlineFrameValues? read;
                try { read = await (DebugInlineReader ?? ReadDebugInlineValuesAsync)(frame, token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { read = null; } // The Debugger pane says what went wrong; the editor just shows no values.
                if (read is null || token.IsCancellationRequested) return;
                values = read;
                if (await ReadPinnedAsync(document, frame, token) is not { } evaluated || token.IsCancellationRequested) return;
                pinned = evaluated;
                _debugInlineRead = (frame, values, pinned);
            }
            var locals = values.Locals.Select(Inline).ToArray();
            var members = values.Members.Select(Inline).ToArray();
            var current = new Dictionary<string, string>(DebugInlineValues.Snapshot(locals, members), StringComparer.Ordinal);
            foreach (var (expression, value) in pinned) current[PinnedExpression.KeyOf(expression)] = value;
            var previous = _debugInlineHistory.Compare(DebugInlineValues.FrameKey(frame.Path, frame.Name), values.Stop, current);
            string text = document.State.Content;
            int stoppedLine = Debugger.TextLineOf(document.State.Path, frame.Line);
            long version = document.State.Version;
            bool all = InlineDebugValues.ShowValues;
            var pins = Debugger.PinnedIn(document.State.Path);
            var notes = await Task.Run(() =>
            {
                var shown = all ? DebugInlineValues.Compute(text, stoppedLine, locals, members, previous, token) : DebugInlineNotes.Empty;
                return pins.Count == 0 ? shown : shown.WithPinned(PinnedValues(text, stoppedLine, pins, pinned, previous));
            }, token);
            if (token.IsCancellationRequested || version != document.State.Version || !ReferenceEquals(document, _debugInlineDocument) || !ReferenceEquals(frame, _debugInlineFrame)) return;
            document.DebugInlineNotes = notes;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }

        static DebugInlineVariable Inline(DapVariable variable) => new(variable.Name, variable.Value, variable.Type.Length == 0 ? null : variable.Type);
    }

    /// <summary>The values of the expressions pinned in the member around the stop. Elsewhere the same name can mean something else.</summary>
    private static List<(int Line, DebugInlineValue Value)> PinnedValues(string text, int stoppedLine, IReadOnlyList<PinnedExpression> pins,
        IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string>? previous)
    {
        var (first, last) = DebugInlineValues.MemberAround(text, stoppedLine);
        var shown = new List<(int, DebugInlineValue)>();
        foreach (var pin in pins)
        {
            if (pin.Line < first || pin.Line > last || !values.TryGetValue(pin.Expression, out var value)) continue;
            bool changed = previous is not null && previous.TryGetValue(PinnedExpression.KeyOf(pin.Expression), out var before) && before != value;
            shown.Add((pin.Line, new DebugInlineValue(pin.Expression, DebugInlineValues.Shorten(value), changed, Pinned: true)));
        }
        return shown;
    }

    private async Task<IReadOnlyDictionary<string, string>?> ReadPinnedAsync(EditorViewModel document, DebugFrame frame, CancellationToken token)
    {
        var (first, last) = DebugInlineValues.MemberAround(document.State.Content, Debugger.TextLineOf(document.State.Path, frame.Line));
        var expressions = Debugger.PinnedIn(document.State.Path).Where(pin => pin.Line >= first && pin.Line <= last).Select(pin => pin.Expression).ToArray();
        if (expressions.Length == 0) return new Dictionary<string, string>();
        return await (PinnedReader ?? Debugger.ReadPinnedAsync)(frame, expressions, token);
    }

    private Task<DebugInlineFrameValues?> ReadDebugInlineValuesAsync(DebugFrame frame, CancellationToken token) =>
        Debugger.ReadInlineValuesAsync(frame, DebugInlineMaxLocals, DebugInlineMaxMembers, token);
}
