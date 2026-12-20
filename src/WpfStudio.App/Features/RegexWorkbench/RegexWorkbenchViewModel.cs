using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.RegexWorkbench;

namespace WpfStudio.App.Features.RegexWorkbench;

/// <summary>What the regular expression workbench needs from the shell.</summary>
public interface IRegexWorkbenchHost
{
    /// <summary>The open solution or folder; what the workbench remembers is kept per workspace.</summary>
    string? WorkspacePath { get; }
    /// <summary>The editor the C# code is inserted into, and the pattern is read from.</summary>
    EditorViewModel? ActiveEditor { get; }
    string DataDirectory { get; }
    CancellationToken Lifetime { get; }
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void RegexWorkbenchOverlayChanged();
}

/// <summary>An option's check box: the user's choice, and why it cannot apply now when it cannot.</summary>
public sealed partial class RegexWorkbenchOptionChoice(RegexWorkbenchOption option) : ObservableObject
{
    public RegexWorkbenchOption Option { get; } = option;
    public RegexOptions Flag => Option.Flag;
    public string Name => Option.Name;
    public string Note => Option.Note;

    /// <summary>What the user ticked. It is kept while the option cannot apply, and applies again once it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChecked))]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnabled), nameof(IsChecked), nameof(ToolTip))]
    public partial string? DisabledReason { get; set; }

    public bool IsEnabled => DisabledReason is null;

    /// <summary>What the box shows: ticked only when chosen and usable.</summary>
    public bool IsChecked
    {
        get => IsChosen && IsEnabled;
        set => IsChosen = value;
    }

    public string ToolTip => DisabledReason ?? Note;
}

/// <summary>A match in the list: its number, place and (shortened) value, and its groups.</summary>
public sealed class RegexWorkbenchMatchRow(RegexWorkbenchMatch match)
{
    public RegexWorkbenchMatch Match { get; } = match;
    public int Number => Match.Number;
    public int Index => Match.Index;
    public int Length => Match.Length;
    public string Value => Match.Value;
    public string Position => $"{Match.Index.ToString(CultureInfo.CurrentCulture)}, {Match.Length.ToString(CultureInfo.CurrentCulture)}";
    public IReadOnlyList<RegexWorkbenchGroupRow> Groups { get; } = match.Groups.Select(group => new RegexWorkbenchGroupRow(group)).ToArray();
    public bool HasGroups => Groups.Count > 0;
}

/// <summary>A group of the selected match, with its captures when it made more than one.</summary>
public sealed class RegexWorkbenchGroupRow(RegexWorkbenchGroup group)
{
    public RegexWorkbenchGroup Group { get; } = group;
    public string Label => Group.Label;
    public string Value => Group.Success ? Group.Value : "(did not take part)";
    public bool Success => Group.Success;
    public string Position => Group.Success ? $"{Group.Index.ToString(CultureInfo.CurrentCulture)}, {Group.Length.ToString(CultureInfo.CurrentCulture)}" : "";

    /// <summary>"3 captures: a, b, c" when the group repeated; empty otherwise.</summary>
    public string Captures => Group.Captures.Count > 1
        ? $"{Group.Captures.Count.ToString(CultureInfo.CurrentCulture)} captures: " + string.Join(", ", Group.Captures.Select(capture => capture.Value))
        : "";
}

/// <summary>A line of the explanation, indented by its depth.</summary>
public sealed class RegexWorkbenchExplanationRow(RegexWorkbenchExplanationLine line)
{
    public RegexWorkbenchExplanationLine Line { get; } = line;
    public string Text => Line.Text;
    public bool IsExplained => Line.IsExplained;
    public double IndentWidth => Line.Depth * 18;
}

/// <summary>A piece of the split, numbered.</summary>
public sealed record RegexWorkbenchSplitRow(int Number, string Value);

/// <summary>A highlighted range of the sample: which of the two alternating colours, or the selected match.</summary>
public sealed record RegexWorkbenchHighlight(int Start, int Length, bool Alternate, bool Selected);

public sealed record RegexWorkbenchTimeoutChoice(TimeSpan Timeout, string Text);

public sealed record RegexWorkbenchCodeFormChoice(RegexWorkbenchCodeForm Form, string Title);

/// <summary>
/// The regular expression workbench: a pattern, its options and sample text, evaluated as you type by the .NET engine off the
/// UI thread (each change cancels the evaluation before it, and every evaluation has a match timeout), with the matches and
/// groups, a replacement and a split, the pattern explained in words, and the C# to paste or insert. What was typed, and the
/// saved expressions, are remembered per workspace in the WpfStudio profile.
/// </summary>
public sealed partial class RegexWorkbenchViewModel : ObservableObject
{
    public const int MatchesTab = 0, ReplaceTab = 1, SplitTab = 2, ExplainTab = 3, CodeTab = 4;
    private readonly IRegexWorkbenchHost _host;
    private readonly IClipboardService _clipboard;
    private readonly WorkspaceStateStore<RegexWorkbenchMemory> _store;
    private CancellationTokenSource? _evaluation;
    private CancellationTokenSource? _pendingSave;
    private bool _loaded;
    private string? _loadedFor;
    private bool _restoring;
    /// <summary>Set while a new evaluation keeps the same match selected, so the sample's selection is not moved under the user.</summary>
    private bool _quiet;

    public RegexWorkbenchViewModel(IRegexWorkbenchHost host, IClipboardService clipboard)
    {
        _host = host;
        _clipboard = clipboard;
        _store = new("regex-workbench", host.DataDirectory);
        Options = RegexWorkbenchOptionRules.All.Select(option => new RegexWorkbenchOptionChoice(option)).ToArray();
        foreach (var option in Options)
            option.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(RegexWorkbenchOptionChoice.IsChosen)) Changed();
            };
        SelectedTimeout = TimeoutChoices[1];
        SelectedCodeForm = CodeForms[0];
    }

    /// <summary>How long after the last keystroke the pattern is evaluated, so fast typing does not start one evaluation per key.</summary>
    internal TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(120);
    /// <summary>The evaluation in flight, or the last one; tests await it instead of sleeping.</summary>
    internal Task Evaluation { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.RegexWorkbenchOverlayChanged();

    [ObservableProperty]
    public partial string Pattern { get; set; } = "";

    [ObservableProperty]
    public partial string Sample { get; set; } = "";

    [ObservableProperty]
    public partial string Replacement { get; set; } = "";

    partial void OnPatternChanged(string value) => Changed();
    partial void OnSampleChanged(string value) => Changed();

    partial void OnReplacementChanged(string value)
    {
        if (SelectedTab == ReplaceTab) Changed(); else SaveSoon();
    }

    public IReadOnlyList<RegexWorkbenchOptionChoice> Options { get; }
    public RegexOptions ChosenOptions => Options.Where(option => option.IsChosen).Aggregate(RegexOptions.None, (flags, option) => flags | option.Flag);

    /// <summary>The options that applied in the last evaluation: the chosen ones the engine and the other options allow.</summary>
    [ObservableProperty]
    public partial RegexOptions EffectiveOptions { get; private set; }

    public IReadOnlyList<RegexWorkbenchTimeoutChoice> TimeoutChoices { get; } =
        [new(TimeSpan.FromMilliseconds(500), "0.5 s"), new(TimeSpan.FromSeconds(2), "2 s"), new(TimeSpan.FromSeconds(10), "10 s")];

    [ObservableProperty]
    public partial RegexWorkbenchTimeoutChoice SelectedTimeout { get; set; }

    partial void OnSelectedTimeoutChanged(RegexWorkbenchTimeoutChoice value)
    {
        Changed();
        UpdateCode();
    }

    /// <summary>Matches, Replace, Split, Explain or C# code.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    partial void OnSelectedTabChanged(int value)
    {
        if (value is ReplaceTab or SplitTab) Schedule();
    }

    // ------------------------------------------------------------------ Results

    [ObservableProperty]
    public partial bool IsPatternValid { get; private set; } = true;

    /// <summary>"Valid pattern with 2 groups", or the engine's message for an invalid one.</summary>
    [ObservableProperty]
    public partial string PatternStatus { get; private set; } = "Type a pattern to see what it matches.";

    /// <summary>Where the engine says the pattern goes wrong, or -1.</summary>
    [ObservableProperty]
    public partial int ErrorOffset { get; private set; } = -1;

    /// <summary>"37 matches in 2 ms".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>A timeout or a refused sample, said in words; null when all went well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsEvaluating { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<RegexWorkbenchMatchRow> Matches { get; private set; } = [];

    [ObservableProperty]
    public partial RegexWorkbenchMatchRow? SelectedMatch { get; set; }

    [ObservableProperty]
    public partial RegexWorkbenchGroupRow? SelectedGroup { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RegexWorkbenchHighlight> Highlights { get; private set; } = [];

    [ObservableProperty]
    public partial string ReplaceResult { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<RegexWorkbenchSplitRow> SplitPieces { get; private set; } = [];

    [ObservableProperty]
    public partial string SplitSummary { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<RegexWorkbenchExplanationRow> Explanation { get; private set; } = [];

    [ObservableProperty]
    public partial RegexWorkbenchExplanationRow? SelectedExplanation { get; set; }

    /// <summary>A sentence about the last action (copied, saved, inserted), shown at the foot of the overlay.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>The view selects this range of the sample text.</summary>
    public event Action<int, int>? SampleSelectionRequested;
    /// <summary>The view selects this range of the pattern.</summary>
    public event Action<int, int>? PatternSelectionRequested;

    partial void OnSelectedMatchChanged(RegexWorkbenchMatchRow? value)
    {
        SelectedGroup = null;
        UpdateHighlights();
        if (value is not null && !_quiet) SampleSelectionRequested?.Invoke(value.Index, value.Length);
    }

    partial void OnSelectedGroupChanged(RegexWorkbenchGroupRow? value)
    {
        if (value is { Success: true } && !_quiet) SampleSelectionRequested?.Invoke(value.Group.Index, value.Group.Length);
    }

    partial void OnSelectedExplanationChanged(RegexWorkbenchExplanationRow? value)
    {
        if (value is not null) PatternSelectionRequested?.Invoke(value.Line.Start, value.Line.Length);
    }

    // ------------------------------------------------------------------ C# code

    public IReadOnlyList<RegexWorkbenchCodeFormChoice> CodeForms { get; } = RegexWorkbenchCodeWriter.Forms.Select(form => new RegexWorkbenchCodeFormChoice(form.Form, form.Title)).ToArray();

    [ObservableProperty]
    public partial RegexWorkbenchCodeFormChoice SelectedCodeForm { get; set; }

    partial void OnSelectedCodeFormChanged(RegexWorkbenchCodeFormChoice value) => UpdateCode();

    [ObservableProperty]
    public partial string Code { get; private set; } = "";

    private void UpdateCode()
    {
        if (SelectedCodeForm is null || SelectedTimeout is null) return;
        Code = RegexWorkbenchCodeWriter.Write(SelectedCodeForm.Form, Pattern, EffectiveOptions, SelectedTimeout.Timeout, SelectedSaved?.Name);
    }

    // ------------------------------------------------------------------ Saved expressions

    public ObservableCollection<RegexWorkbenchSavedExpression> Saved { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteExpressionCommand))]
    public partial RegexWorkbenchSavedExpression? SelectedSaved { get; set; }

    [ObservableProperty]
    public partial string SaveName { get; set; } = "";

    partial void OnSelectedSavedChanged(RegexWorkbenchSavedExpression? value)
    {
        if (value is null) return;
        _restoring = true;
        try
        {
            Pattern = value.Pattern;
            Replacement = value.Replacement;
            foreach (var option in Options) option.IsChosen = (value.Options & option.Flag) != 0;
            SaveName = value.Name;
        }
        finally
        {
            _restoring = false;
        }
        Changed();
    }

    [RelayCommand]
    private Task SaveExpressionAsync()
    {
        var list = RegexWorkbenchMemory.Save(Saved, new(SaveName, Pattern, ChosenOptions, Replacement), out var problem);
        if (list is null)
        {
            Notice = problem;
            return Task.CompletedTask;
        }
        var name = SaveName.Trim();
        Refill(list);
        SelectedSaved = Saved.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        Notice = _loadedFor is null ? $"Saved \u201C{name}\u201D for this session. Open a solution or folder to keep saved expressions." : $"Saved \u201C{name}\u201D.";
        return SaveNowAsync();
    }

    private bool CanDeleteExpression() => SelectedSaved is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteExpression))]
    private Task DeleteExpressionAsync()
    {
        if (SelectedSaved is not { } selected) return Task.CompletedTask;
        Refill(RegexWorkbenchMemory.Delete(Saved, selected.Name));
        SelectedSaved = null;
        Notice = $"Deleted \u201C{selected.Name}\u201D.";
        return SaveNowAsync();
    }

    private void Refill(IReadOnlyList<RegexWorkbenchSavedExpression> list)
    {
        Saved.Clear();
        foreach (var item in list) Saved.Add(item);
    }

    // ------------------------------------------------------------------ Opening and closing

    [RelayCommand]
    public async Task OpenAsync()
    {
        await LoadAsync();
        Notice = null;
        IsOpen = true;
        InsertAtCaretCommand.NotifyCanExecuteChanged();
        Schedule();
    }

    /// <summary>
    /// Takes the C# string literal the caret is in, as the string it stands for, with the RegexOptions written beside it, and
    /// opens the workbench with them. Says why in the status bar when there is no C# editor or no literal at the caret.
    /// </summary>
    [RelayCommand]
    public async Task OpenFromCaretAsync()
    {
        if (_host.ActiveEditor is not { } editor || editor.State.Extension != ".cs")
        {
            _host.ShowStatus("Open a C# file and put the caret in a string literal to open its pattern in the workbench.");
            return;
        }
        var literal = RegexWorkbenchCSharpLiteral.ReadAt(editor.State.Content, editor.State.CaretOffset, out var problem);
        if (literal is null)
        {
            _host.ShowStatus(problem ?? "The caret is not in a string literal.");
            return;
        }
        await LoadAsync();
        _restoring = true;
        try
        {
            SelectedSaved = null;
            Pattern = literal.Pattern;
            foreach (var option in Options) option.IsChosen = (literal.Options & option.Flag) != 0;
        }
        finally
        {
            _restoring = false;
        }
        Notice = $"Opened the pattern from {editor.State.Name}.";
        IsOpen = true;
        InsertAtCaretCommand.NotifyCanExecuteChanged();
        Schedule();
        SaveSoon();
    }

    [RelayCommand]
    private Task CloseAsync()
    {
        if (!IsOpen) return Task.CompletedTask;
        IsOpen = false;
        _evaluation?.Cancel();
        return SaveNowAsync();
    }

    // ------------------------------------------------------------------ Copy and insert

    [RelayCommand]
    private void Copy() => Notice = _clipboard.TrySetText(Code) ? "Copied the C# code." : "The clipboard is in use by another application. Try again in a moment.";

    /// <summary>The active editor when it is a C# file that can be edited.</summary>
    private EditorViewModel? CodeTarget => _host.ActiveEditor is { IsReadOnly: false } editor && editor.State.Extension == ".cs" ? editor : null;

    /// <summary>Whether Insert at caret has somewhere to go; asked again each time the overlay opens.</summary>
    public bool CanInsert => CodeTarget is not null;

    /// <summary>
    /// Inserts the code at the active C# editor's caret, indented like the caret's line, with
    /// <c>using System.Text.RegularExpressions;</c> added after the file's usings when it has none, as one undo step.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanInsert))]
    private void InsertAtCaret()
    {
        if (CodeTarget is not { } editor)
        {
            Notice = "Open a C# file in the editor to insert the code there.";
            return;
        }
        var content = editor.State.Content;
        var caret = Math.Clamp(editor.State.CaretOffset, 0, content.Length);
        var lineStart = caret == 0 ? 0 : content.LastIndexOf('\n', caret - 1) + 1;
        var indentation = new string(content[lineStart..caret].TakeWhile(c => c is ' ' or '\t').ToArray());
        var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var code = RegexWorkbenchCodeWriter.Write(SelectedCodeForm.Form, Pattern, EffectiveOptions, SelectedTimeout.Timeout, SelectedSaved?.Name, newline);
        var edits = new List<TextReplacement> { new(caret, 0, RegexWorkbenchCodeWriter.Indent(code, indentation, newline)) };
        if (RegexWorkbenchCodeWriter.UsingInsertion(content, newline) is { } directive && directive.Offset < caret) edits.Add(new(directive.Offset, 0, directive.Text));
        if (editor.ApplyReplacements?.Invoke(edits) != true)
            editor.State.Content = WhitespaceCleanup.Apply(content, edits.OrderBy(edit => edit.Start).ToArray());
        IsOpen = false;
        SaveNowAsync().Forget(fault => _host.ShowStatus(fault.Message));
        _host.ShowStatus($"Inserted the {SelectedCodeForm.Title} in {editor.State.Name}.");
    }

    // ------------------------------------------------------------------ Evaluation

    private void Changed()
    {
        if (_restoring) return;
        Notice = null;
        Schedule();
        SaveSoon();
    }

    /// <summary>Starts an evaluation of what is typed now, cancelling the one before; does nothing while the overlay is closed.</summary>
    private void Schedule()
    {
        if (!IsOpen) return;
        _evaluation?.Cancel();
        _evaluation?.Dispose();
        _evaluation = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        Evaluation = EvaluateAsync(_evaluation.Token);
    }

    private async Task EvaluateAsync(CancellationToken token)
    {
        var (pattern, sample, replacement, chosen, timeout, tab) = (Pattern, Sample, Replacement, ChosenOptions, SelectedTimeout.Timeout, SelectedTab);
        try
        {
            IsEvaluating = true;
            if (Debounce > TimeSpan.Zero) await Task.Delay(Debounce, token);
            var (states, effective, explanation, evaluation, groups) = await Task.Run(() =>
            {
                var states = RegexWorkbenchOptionRules.Evaluate(chosen, pattern);
                var effective = RegexWorkbenchOptionRules.Effective(chosen, pattern);
                var explanation = RegexWorkbenchExplainer.Lines(pattern, effective);
                var evaluation = RegexWorkbenchEvaluator.Evaluate(new(pattern, effective, sample, timeout,
                    tab == ReplaceTab ? replacement : null, tab == SplitTab), token);
                var groups = evaluation.Error is null ? new Regex(pattern, effective).GetGroupNumbers().Length - 1 : 0;
                return (states, effective, explanation, evaluation, groups);
            }, token);
            if (token.IsCancellationRequested) return;
            Apply(states, effective, explanation, evaluation, groups);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (!token.IsCancellationRequested) IsEvaluating = false;
        }
    }

    private void Apply(IReadOnlyList<RegexWorkbenchOptionState> states, RegexOptions effective, IReadOnlyList<RegexWorkbenchExplanationLine> explanation,
        RegexWorkbenchEvaluation evaluation, int groups)
    {
        foreach (var state in states)
            Options.First(option => option.Flag == state.Option.Flag).DisabledReason = state.DisabledReason;
        EffectiveOptions = effective;
        Explanation = explanation.Select(line => new RegexWorkbenchExplanationRow(line)).ToArray();
        if (evaluation.Error is { } error)
        {
            IsPatternValid = false;
            ErrorOffset = error.Offset;
            PatternStatus = error.Message;
        }
        else
        {
            IsPatternValid = true;
            ErrorOffset = -1;
            PatternStatus = Pattern.Length == 0 ? "An empty pattern matches at every position." : groups switch
            {
                0 => "Valid pattern, no groups.",
                1 => "Valid pattern with 1 group.",
                _ => $"Valid pattern with {groups.ToString(CultureInfo.CurrentCulture)} groups.",
            };
        }
        Problem = evaluation.Problem;
        Summary = evaluation.Summary;
        // Read before the list changes: a list box showing the old list clears its selection when the list is replaced.
        var (selected, group) = (SelectedMatch?.Number, SelectedGroup?.Group.Number);
        Matches = evaluation.Matches.Select(match => new RegexWorkbenchMatchRow(match)).ToArray();
        // The same match number stays selected while typing, without moving the sample's selection under the user.
        var keep = Matches.FirstOrDefault(match => match.Number == selected);
        _quiet = true;
        try
        {
            SelectedMatch = keep;
            SelectedGroup = keep?.Groups.FirstOrDefault(candidate => candidate.Group.Number == group);
        }
        finally
        {
            _quiet = false;
        }
        UpdateHighlights();
        if (evaluation.ReplaceResult is { } replaced) ReplaceResult = replaced;
        if (evaluation.SplitPieces is { } pieces)
        {
            SplitPieces = pieces.Take(RegexWorkbenchEvaluator.MaxSplitPieces).Select((piece, index) => new RegexWorkbenchSplitRow(index + 1, RegexWorkbenchEvaluator.Shorten(piece))).ToArray();
            SplitSummary = pieces.Count > RegexWorkbenchEvaluator.MaxSplitPieces
                ? $"More than {RegexWorkbenchEvaluator.MaxSplitPieces.ToString("N0", CultureInfo.CurrentCulture)} pieces: the first {RegexWorkbenchEvaluator.MaxSplitPieces.ToString("N0", CultureInfo.CurrentCulture)} are listed"
                : pieces.Count == 1 ? "1 piece" : $"{pieces.Count.ToString("N0", CultureInfo.CurrentCulture)} pieces";
        }
        else if (evaluation.Error is not null || evaluation.TimedOut)
        {
            ReplaceResult = "";
            SplitPieces = [];
            SplitSummary = "";
        }
        UpdateCode();
    }

    private void UpdateHighlights()
    {
        var selected = SelectedMatch?.Number;
        Highlights = Matches.Where(match => match.Length > 0 || match.Number == selected)
            .Select(match => new RegexWorkbenchHighlight(match.Index, match.Length, match.Number % 2 == 0, match.Number == selected)).ToArray();
    }

    // ------------------------------------------------------------------ Remembered per workspace

    private async Task LoadAsync()
    {
        var workspace = _host.WorkspacePath;
        if (_loaded && string.Equals(workspace, _loadedFor, StringComparison.OrdinalIgnoreCase)) return;
        if (_loaded) await SaveNowAsync();
        _loaded = true;
        _loadedFor = workspace;
        var memory = workspace is null ? RegexWorkbenchMemory.Empty : (await _store.LoadAsync(workspace, _host.Lifetime)).FirstOrDefault() ?? RegexWorkbenchMemory.Empty;
        _restoring = true;
        try
        {
            Pattern = memory.Pattern;
            Sample = memory.Sample;
            Replacement = memory.Replacement;
            foreach (var option in Options) option.IsChosen = (memory.Options & option.Flag) != 0;
            SelectedTimeout = TimeoutChoices.FirstOrDefault(choice => Math.Abs(choice.Timeout.TotalSeconds - memory.TimeoutSeconds) < 0.001) ?? TimeoutChoices[1];
            SelectedSaved = null;
            Refill(memory.Saved ?? []);
            SaveName = "";
        }
        finally
        {
            _restoring = false;
        }
    }

    private RegexWorkbenchMemory Snapshot() => new(Pattern, ChosenOptions, Sample, Replacement, SelectedTimeout.Timeout.TotalSeconds, [.. Saved]);

    /// <summary>Saves a moment after the last change, so typing writes the file once rather than per key.</summary>
    private void SaveSoon()
    {
        if (_restoring || _loadedFor is null) return;
        _pendingSave?.Cancel();
        _pendingSave?.Dispose();
        _pendingSave = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        var token = _pendingSave.Token;
        SaveLaterAsync(token).Forget(fault => _host.ShowStatus(fault.Message));
    }

    private async Task SaveLaterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await SaveNowAsync();
    }

    /// <summary>Writes what the workbench holds now for the workspace it was loaded for; a failed write is said, not thrown.</summary>
    internal async Task SaveNowAsync()
    {
        _pendingSave?.Cancel();
        if (_loadedFor is not { } workspace) return;
        try
        {
            await _store.SaveAsync(workspace, [Snapshot().ForStorage()], _host.Lifetime);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _host.ShowStatus("The regular expression workbench could not save what it remembers: " + exception.Message);
        }
    }
}
