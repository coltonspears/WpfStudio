using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// A list that an extension has opened itself.
/// </summary>
internal sealed class ListSession : GuestSession, ICompletionSession
{
    private readonly ObservableCollection<CompletionSet> _sets = [];

    /// <summary>
    /// Makes a list that isn't open yet.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="trigger">The place that it is about.</param>
    /// <param name="services">What it takes.</param>
    public ListSession(EditorView view, ITrackingPoint trigger, SessionServices services)
        : base(view, trigger, services) => CompletionSets = new ReadOnlyObservableCollection<CompletionSet>(_sets);

    /// <inheritdoc/>
    public event EventHandler<ValueChangedEventArgs<CompletionSet?>>? SelectedCompletionSetChanged;

    /// <inheritdoc/>
    public event EventHandler? Committed;

    /// <inheritdoc/>
    public ReadOnlyObservableCollection<CompletionSet> CompletionSets { get; }

    /// <inheritdoc/>
    public CompletionSet? SelectedCompletionSet
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            var before = field;
            field = value;
            Services.Guard.RaiseEvent(this, SelectedCompletionSetChanged, new ValueChangedEventArgs<CompletionSet?>(before, value));
        }
    }

    /// <inheritdoc/>
    public bool IsStarted { get; private set; }

    /// <inheritdoc/>
    public override void Start()
    {
        if (IsStarted || IsDismissed)
        {
            return;
        }

        IsStarted = true;
        Collect();
        if (_sets.Count == 0)
        {
            Dismiss();

            return;
        }

        Show(() => new ListPresenter(this));
        View.Caret.PositionChanged += OnCaretMoved;
        View.TextBuffer.PostChanged += OnTextChanged;
    }

    /// <inheritdoc/>
    public override void Recalculate()
    {
        var name = SelectedCompletionSet?.Moniker;
        Collect();
        if (_sets.Count == 0)
        {
            Dismiss();

            return;
        }

        SelectedCompletionSet = _sets.FirstOrDefault(set => set.Moniker == name) ?? SelectedCompletionSet;
        TellRecalculated();
    }

    /// <inheritdoc/>
    public override bool Match()
    {
        if (SelectedCompletionSet is not { } set)
        {
            return false;
        }

        Services.Guard.CallExtensionPoint(set, set.SelectBestMatch);

        return set.SelectionStatus.IsSelected;
    }

    /// <inheritdoc/>
    public void Filter()
    {
        if (SelectedCompletionSet is { } set)
        {
            Services.Guard.CallExtensionPoint(set, set.Filter);
            Match();
        }
    }

    /// <inheritdoc/>
    public void Commit()
    {
        if (SelectedCompletionSet is { SelectionStatus.Completion: { } entry } set)
        {
            if (entry is ICustomCommit own)
            {
                Services.Guard.CallExtensionPoint(entry, own.Commit);
            }
            else if (entry.InsertionText is { } text)
            {
                View.TextBuffer.Replace(set.ApplicableTo.GetSpan(View.TextSnapshot), text);
            }

            Services.Guard.RaiseEvent(this, Committed);
        }

        Dismiss();
    }

    /// <inheritdoc/>
    public override void Dismiss()
    {
        View.Caret.PositionChanged -= OnCaretMoved;
        View.TextBuffer.PostChanged -= OnTextChanged;
        base.Dismiss();
    }

    private void Collect()
    {
        List<CompletionSet> found = [];
        foreach (var source in ListSources.Of(View, Services))
        {
            Services.Guard.CallExtensionPoint(source, () => source.AugmentCompletionSession(this, found));
        }

        _sets.Clear();
        foreach (var set in found.Where(set => set is { Completions.Count: > 0 } or { CompletionBuilders.Count: > 0 }))
        {
            Services.Guard.CallExtensionPoint(set, set.SelectBestMatch);
            _sets.Add(set);
        }

        SelectedCompletionSet = _sets.FirstOrDefault(set => set.SelectionStatus.IsSelected) ?? _sets.FirstOrDefault();
    }

    private void OnCaretMoved(object? sender, CaretPositionChangedEventArgs e)
    {
        if (SelectedCompletionSet is { ApplicableTo: { } span } && !Contains(span.GetSpan(View.TextSnapshot), e.NewPosition.BufferPosition))
        {
            Dismiss();
        }
    }

    private void OnTextChanged(object? sender, EventArgs e) => Match();

    private static bool Contains(SnapshotSpan span, SnapshotPoint point) => point.Position >= span.Start.Position && point.Position <= span.End.Position;
}
