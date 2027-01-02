using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.VisualStudio.Language.Intellisense;
using Entry = Microsoft.VisualStudio.Language.Intellisense.Completion;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// A list that an extension has opened.
/// </summary>
internal sealed partial class ListViewModel : ObservableObject
{
    private readonly ICompletionSession _session;

    /// <summary>
    /// Shows a list.
    /// </summary>
    /// <param name="session">The list.</param>
    public ListViewModel(ICompletionSession session)
    {
        _session = session;
        session.SelectedCompletionSetChanged += (_, e) => Set = e.NewValue;
        Set = session.SelectedCompletionSet;
    }

    /// <summary>
    /// The groups of entries to choose from.
    /// </summary>
    public IReadOnlyList<CompletionSet> Sets => _session.CompletionSets;

    /// <summary>
    /// Whether there is more than one group.
    /// </summary>
    public bool HasSeveralSets => _session.CompletionSets.Count > 1;

    /// <summary>
    /// The group that shows.
    /// </summary>
    [ObservableProperty]
    public partial CompletionSet? Set { get; set; }

    /// <summary>
    /// The entries of the group.
    /// </summary>
    [ObservableProperty]
    public partial IList<Entry> Entries { get; private set; } = [];

    /// <summary>
    /// The selected entry.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    public partial Entry? Selected { get; set; }

    /// <summary>
    /// Whether there is more to say about the selected entry.
    /// </summary>
    public bool HasDescription => !string.IsNullOrEmpty(Selected?.Description);

    [RelayCommand]
    private void Accept() => _session.Commit();

    /// <summary>
    /// Selects another entry.
    /// </summary>
    /// <param name="distance">How far it is from the selected one.</param>
    /// <returns>False when there is none to select.</returns>
    public bool Move(int distance)
    {
        if (Entries.Count == 0)
        {
            return false;
        }

        var index = Selected is null ? -1 : Entries.IndexOf(Selected);
        Selected = Entries[Math.Clamp(index + distance, 0, Entries.Count - 1)];

        return true;
    }

    partial void OnSetChanged(CompletionSet? oldValue, CompletionSet? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.SelectionStatusChanged -= OnStatusChanged;
        }

        if (newValue is null)
        {
            return;
        }

        _session.SelectedCompletionSet = newValue;
        Entries = newValue.Completions;
        Selected = newValue.SelectionStatus.Completion;
        newValue.SelectionStatusChanged += OnStatusChanged;
    }

    // The list box lets go of the entry while it is filtered. That is no choice of the user's.
    partial void OnSelectedChanged(Entry? value)
    {
        if (value is not null && Set is { } set && !ReferenceEquals(set.SelectionStatus.Completion, value))
        {
            set.SelectionStatus = new CompletionSelectionStatus(value, isSelected: true, isUnique: Entries.Count == 1);
        }
    }

    private void OnStatusChanged(object? sender, ValueChangedEventArgs<CompletionSelectionStatus> e) => Selected = e.NewValue.Completion;
}
