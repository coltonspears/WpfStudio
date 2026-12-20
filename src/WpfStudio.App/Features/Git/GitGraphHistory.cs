using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// The graph column of the History tab: lanes, merges and forks of the loaded commits, computed off the UI thread once per
/// loaded page (a page appended continues from the lanes the last one left open). A filtered list or search results are not
/// one line of history, so the column is hidden for them, including a file's history.
/// </summary>
public sealed partial class CommitHistoryViewModel
{
    private long _graphRevision;
    // The last layout computed, kept while the column is hidden so showing it again costs nothing.
    private GitGraphLayout? _graphLayout;

    /// <summary>The graph rows of <see cref="History"/>; null while the column is hidden.</summary>
    [ObservableProperty]
    public partial GitGraphLayout? Graph { get; private set; }

    /// <summary>The list shows the branch's history as Git walked it: not filtered and not a search.</summary>
    public bool ShowsGraph => SearchKind == GitHistorySearchKind.Loaded && _searchResults is null && !IsHistoryFiltered;

    /// <summary>Called whenever the visible history changes.</summary>
    private void UpdateGraph()
    {
        var revision = ++_graphRevision;
        if (!ShowsGraph || History.Count == 0)
        {
            Graph = null;
            return;
        }
        var commits = History.Select(GitGraphCommit.From).ToArray();
        var previous = _graphLayout ?? GitGraphLayout.Empty;
        // Rows already computed stay on screen while the new page's are worked out.
        Graph = _graphLayout;
        ComputeGraphAsync(previous, commits, revision).Forget();
    }

    private async Task ComputeGraphAsync(GitGraphLayout previous, GitGraphCommit[] commits, long revision)
    {
        var layout = await Task.Run(() => previous.Extend(commits));
        if (revision != _graphRevision) return; // The history changed again meanwhile.
        _graphLayout = layout;
        Graph = layout;
    }
}
