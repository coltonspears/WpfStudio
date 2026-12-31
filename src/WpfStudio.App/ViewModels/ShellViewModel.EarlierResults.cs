using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>The lists the Search pane showed before the one it shows now, so looking up one thing does not lose the other.</summary>
public sealed partial class ShellViewModel
{
    private const int EarlierResultsKept = 12;

    /// <summary>A list as it was shown.</summary>
    /// <param name="Title">What it is, as the line above the list says it.</param>
    /// <param name="Rows">Its places.</param>
    /// <param name="Search">The text search it came from, which Replace works from.</param>
    public sealed record EarlierResultList(string Title, IReadOnlyList<NavigationResult> Rows, object? Search)
    {
        public string Menu => Title.Replace("_", "__", StringComparison.Ordinal);
    }

    /// <summary>The most recent first.</summary>
    public ObservableCollection<EarlierResultList> EarlierResults { get; } = [];

    public bool HasEarlierResults => EarlierResults.Count > 0;

    /// <summary>Puts the list that is shown among the earlier ones. A step of a walk through callers is in the walk's own chain.</summary>
    private void KeepResults()
    {
        if (_showingCalls || SearchResults.Count == 0 || SearchResultsTitle.Length == 0 || IsSearching) return;
        var kept = new EarlierResultList(SearchResultsTitle, [.. SearchResults], _textSearch);
        if (EarlierResults.FirstOrDefault(earlier => earlier.Title == kept.Title) is { } same) EarlierResults.Remove(same);
        EarlierResults.Insert(0, kept);
        while (EarlierResults.Count > EarlierResultsKept) EarlierResults.RemoveAt(EarlierResults.Count - 1);
        EarlierResultsChanged();
    }

    private void ForgetEarlierResults()
    {
        EarlierResults.Clear();
        EarlierResultsChanged();
    }

    private void EarlierResultsChanged()
    {
        OnPropertyChanged(nameof(HasEarlierResults));
        ShowEarlierResultsCommand.NotifyCanExecuteChanged();
    }

    private bool CanShowEarlierResults(EarlierResultList? earlier) => HasEarlierResults;

    /// <summary>Shows a list again, or the one before when none is given. The list it replaces becomes the most recent earlier one.</summary>
    [RelayCommand(CanExecute = nameof(CanShowEarlierResults))]
    private void ShowEarlierResults(EarlierResultList? earlier)
    {
        if ((earlier ?? EarlierResults.FirstOrDefault()) is not { } chosen) return;
        EarlierResults.Remove(chosen);
        ShowResults(chosen.Title, chosen.Rows);
        SearchResultsTitle = chosen.Title;
        _textSearch = chosen.Search as TextSearchRun;
        NotifyReplaceAvailable();
        EarlierResultsChanged();
        Status = chosen.Title;
    }
}
