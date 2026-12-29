using System.Windows.Threading;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// The uses of the C# name at the caret: found by the language service a moment after the caret comes to rest, kept while it stays
/// in one of them, and gone with the next edit. The editor marks them, and Ctrl+Shift+Down and Up go from one to the next.
/// </summary>
internal sealed class SymbolUseMarks
{
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(150);
    // What was just typed has to be analyzed for the answer, so that waits until the typing does.
    private static readonly TimeSpan RestAfterEdit = TimeSpan.FromMilliseconds(800);
    private readonly EditorSurface _owner;
    private readonly Func<EditorViewModel, int, CancellationToken, Task<IReadOnlyList<SymbolUse>>> _find;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _asking;
    private IReadOnlyList<SymbolUse> _uses = [];
    private bool? _goingForward;

    public SymbolUseMarks(EditorSurface owner)
        : this(owner, (model, offset, token) => model.SymbolUsesAsync(offset, token))
    {
    }

    /// <param name="owner">The editor whose caret is followed.</param>
    /// <param name="find">Gives the uses of what is named at an offset; the language service, except in tests.</param>
    internal SymbolUseMarks(EditorSurface owner, Func<EditorViewModel, int, CancellationToken, Task<IReadOnlyList<SymbolUse>>> find)
    {
        _owner = owner;
        _find = find;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = Rest
        };
        _timer.Tick += (_, _) => Ask();
        owner.TextArea.Caret.PositionChanged += (_, _) => Follow();
        owner.TextArea.SelectionChanged += (_, _) => Changed?.Invoke();
        owner.TextChanged += (_, _) => Forget(RestAfterEdit);
    }

    /// <summary>What <see cref="Shown"/> gives is something else now.</summary>
    public event Action? Changed;

    /// <summary>
    /// The uses to mark: none while a stretch of text is selected, unless that is the name itself, and none for a name that is used
    /// only where the caret is.
    /// </summary>
    public IReadOnlyList<SymbolUse> Shown => _uses.Count > 1 && _owner.ViewModel?.Preferences?.HighlightUses != false
        && (_owner.SelectionLength == 0 || _uses.Any(use => use.Start == _owner.SelectionStart && use.Length == _owner.SelectionLength)) ? _uses : [];

    private bool Applies => _owner.Leads && _owner.ViewModel is { IsCSharp: true, IsReadOnly: false };

    /// <summary>Another document, or none: what was found belonged to the last one.</summary>
    public void Reset() => Forget(Rest);

    /// <summary>Goes to the use after or before the caret, round the end of the file. False when there is no name at the caret, or no other use of it.</summary>
    public bool Go(bool forward)
    {
        if (IndexAt(_owner.CaretOffset) is var at && at >= 0) return Go(forward, at);
        if (!Applies || !IsAtName())
        {
            var words = EditorGuides.WordsLike(_owner.Document, _owner.CaretOffset);
            return GoTo(words, words.FindIndex(word => word.Start <= _owner.CaretOffset && _owner.CaretOffset <= word.Start + word.Length), forward);
        }
        // Pressed before the caret came to rest: it goes there as soon as the uses are known.
        _goingForward = forward;
        Ask();
        return true;
    }

    private bool Go(bool forward, int at) => GoTo([.. _uses.Select(use => (use.Start, use.Length))], at, forward);

    private bool GoTo(List<(int Start, int Length)> places, int at, bool forward)
    {
        if (places.Count < 2 || at < 0) return false;
        _owner.TextArea.ClearSelection();
        _owner.CaretOffset = places[(at + (forward ? 1 : places.Count - 1)) % places.Count].Start;
        _owner.RevealCaret();
        return true;
    }

    private int IndexAt(int offset)
    {
        for (var index = 0; index < _uses.Count; index++)
        {
            if (_uses[index].Start <= offset && offset <= _uses[index].Start + _uses[index].Length) return index;
        }
        return -1;
    }

    private void Follow()
    {
        // The caret moves with every letter typed, and the wait after an edit is the longer one.
        if (_uses.Count > 0 && IndexAt(_owner.CaretOffset) >= 0) return;
        Forget(_timer is { IsEnabled: true } && _timer.Interval == RestAfterEdit ? RestAfterEdit : Rest);
    }

    private void Forget(TimeSpan rest)
    {
        _timer.Stop();
        _asking?.Cancel();
        _goingForward = null;
        if (_uses.Count > 0)
        {
            _uses = [];
            Changed?.Invoke();
        }
        if (!Applies || _owner.ViewModel?.Preferences?.HighlightUses == false || !IsAtName()) return;
        _timer.Interval = rest;
        _timer.Start();
    }

    private bool IsAtName()
    {
        int caret = _owner.CaretOffset;
        var document = _owner.Document;
        return caret < document.TextLength && EditorGuides.IsWordPart(document.GetCharAt(caret)) || caret > 0 && caret <= document.TextLength && EditorGuides.IsWordPart(document.GetCharAt(caret - 1));
    }

    private void Ask()
    {
        _timer.Stop();
        if (_owner.ViewModel is { } model && Applies) AskAsync(model).Forget(model.ReportFault);
    }

    private async Task AskAsync(EditorViewModel model)
    {
        _asking?.Cancel();
        _asking?.Dispose();
        _asking = new CancellationTokenSource();
        var token = _asking.Token;
        int caret = _owner.CaretOffset;
        IReadOnlyList<SymbolUse> found;
        try
        {
            found = await _find(model, caret, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // A buffer that moved on, or a file outside the loaded projects: there is nothing to mark.
            return;
        }
        if (token.IsCancellationRequested || !ReferenceEquals(model, _owner.ViewModel)) return;
        _uses = found;
        Changed?.Invoke();
        if (_goingForward is not { } forward) return;
        _goingForward = null;
        if (IndexAt(_owner.CaretOffset) is var at && at >= 0) Go(forward, at);
    }
}
