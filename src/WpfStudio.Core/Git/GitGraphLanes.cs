namespace WpfStudio.Core.Git;

/// <summary>A commit as the graph sees it: its ID and its parents' IDs, first parent first.</summary>
public readonly record struct GitGraphCommit(string Id, IReadOnlyList<string> Parents)
{
    /// <summary>From a history commit's space-separated parent IDs.</summary>
    public static GitGraphCommit From(GitCommit commit) => new(commit.Id, commit.ParentIds.Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// One line of a row of the graph, between two lane positions. Above the commit's dot it runs from the row's top edge at
/// <see cref="From"/> to the dot's height at <see cref="To"/>; below the dot it runs from the dot's height at <see cref="From"/>
/// to the row's bottom edge at <see cref="To"/>. Equal ends are a straight line; different ends a curve (a merge or a fork).
/// </summary>
public readonly record struct GitGraphEdge(int From, int To, int Color);

/// <summary>The graph beside one commit: its dot's lane and colour and the lines above and below it.</summary>
public sealed record GitGraphRow(int Lane, int Color, IReadOnlyList<GitGraphEdge> Above, IReadOnlyList<GitGraphEdge> Below)
{
    /// <summary>Lanes this row touches: one more than the highest position it uses.</summary>
    public int Width => Math.Max(Lane, Math.Max(Above.Select(e => Math.Max(e.From, e.To)).DefaultIfEmpty(0).Max(), Below.Select(e => Math.Max(e.From, e.To)).DefaultIfEmpty(0).Max())) + 1;
    public bool IsMerge => Below.Any(edge => edge.From == Lane && edge.To != Lane);

    /// <summary>How many lanes at <paramref name="maximum"/> or beyond are open at this row: they collapse into a "+n" marker.</summary>
    public int Overflow(int maximum) => Above.Select(edge => edge.From).Concat(Below.Select(edge => edge.To)).Append(Lane)
        .Where(lane => lane >= maximum).Distinct().Count();

    public override string ToString() =>
        $"{Lane}:{Color} [{string.Join(" ", Above.Select(e => $"{e.From}>{e.To}:{e.Color}"))}] [{string.Join(" ", Below.Select(e => $"{e.From}>{e.To}:{e.Color}"))}]";
}

/// <summary>
/// The lanes of a commit graph for history listed newest first, as <c>git log</c> lists it. Each open lane waits for one commit
/// (the parent its line leads to). A commit takes the lane that waits for it, or a new one when none does (a branch tip, or a
/// branch whose newer commits are not listed); other lanes waiting for it end in its dot (merging lines). Its first parent
/// continues its lane; every further parent gets a lane of its own unless one already waits for it.
/// Rows only depend on the commits before them, so appending a page keeps the rows and colours already computed.
/// </summary>
public sealed class GitGraphLanes
{
    /// <summary>Lanes drawn side by side; lanes beyond collapse into a "+n" marker.</summary>
    public const int MaximumLanes = 12;
    private readonly List<(string Id, int Color)?> _lanes = [];
    private int _nextColor;

    public GitGraphLanes Clone()
    {
        var copy = new GitGraphLanes { _nextColor = _nextColor };
        copy._lanes.AddRange(_lanes);
        return copy;
    }

    public GitGraphRow Add(GitGraphCommit commit)
    {
        var lane = _lanes.FindIndex(open => open?.Id == commit.Id);
        var above = new List<GitGraphEdge>();
        for (var index = 0; index < _lanes.Count; index++)
            if (_lanes[index] is { } open) above.Add(new(index, open.Id == commit.Id ? lane : index, open.Color));
        // Lines that end in this commit: every lane that waited for it but the one it takes.
        for (var index = 0; index < _lanes.Count; index++)
            if (index != lane && _lanes[index]?.Id == commit.Id) _lanes[index] = null;
        if (lane < 0)
        {
            lane = FreeLane(0);
            _lanes[lane] = (commit.Id, _nextColor++);
        }
        var color = _lanes[lane]!.Value.Color;
        var below = new List<GitGraphEdge>();
        var targets = new List<int>();
        if (commit.Parents.Count == 0) _lanes[lane] = null;
        else
        {
            _lanes[lane] = (commit.Parents[0], color);
            foreach (var parent in commit.Parents.Skip(1).Distinct(StringComparer.Ordinal))
            {
                if (string.Equals(parent, commit.Parents[0], StringComparison.Ordinal)) continue;
                var target = _lanes.FindIndex(open => open?.Id == parent);
                if (target < 0)
                {
                    target = FreeLane(lane + 1);
                    _lanes[target] = (parent, _nextColor++);
                }
                targets.Add(target);
            }
        }
        for (var index = 0; index < _lanes.Count; index++)
        {
            if (_lanes[index] is not { } open) continue;
            // A lane opened here for a merged parent only has the curve from the dot; one that was already open goes on as well.
            var openedHere = targets.Contains(index) && !above.Any(edge => edge.From == index && edge.To == index);
            if (index == lane) below.Add(new(lane, lane, color));
            else if (!openedHere) below.Add(new(index, index, open.Color));
        }
        foreach (var target in targets) below.Add(new(lane, target, _lanes[target]!.Value.Color));
        while (_lanes.Count > 0 && _lanes[^1] is null) _lanes.RemoveAt(_lanes.Count - 1);
        return new(lane, color, above, below);
    }

    /// <summary>The first free lane from <paramref name="start"/>, or a new one at the right.</summary>
    private int FreeLane(int start)
    {
        for (var index = start; index < _lanes.Count; index++)
            if (_lanes[index] is null) return index;
        _lanes.Add(null);
        return _lanes.Count - 1;
    }
}

/// <summary>
/// The graph rows of a loaded history, by commit ID, and the lane state after its last commit so the next page continues it.
/// Immutable: <see cref="Extend"/> returns a new layout and leaves this one to the rows that still show it.
/// </summary>
public sealed class GitGraphLayout
{
    private readonly GitGraphLanes _lanes;
    private readonly string[] _ids;
    private readonly Dictionary<string, GitGraphRow> _rows;

    public static GitGraphLayout Empty { get; } = new(new GitGraphLanes(), [], new(StringComparer.Ordinal), 0);

    private GitGraphLayout(GitGraphLanes lanes, string[] ids, Dictionary<string, GitGraphRow> rows, int width)
    {
        _lanes = lanes;
        _ids = ids;
        _rows = rows;
        Width = width;
    }

    /// <summary>The widest row, in lanes.</summary>
    public int Width { get; }
    /// <summary>Lane positions to leave room for: at most <see cref="GitGraphLanes.MaximumLanes"/>, plus one for the "+n" marker.</summary>
    public int Columns => Width > GitGraphLanes.MaximumLanes ? GitGraphLanes.MaximumLanes + 1 : Width;
    public int Count => _ids.Length;
    public GitGraphRow? RowOf(string id) => _rows.GetValueOrDefault(id);

    /// <summary>
    /// The layout of <paramref name="commits"/> (the whole loaded history, newest first). When this layout's commits begin
    /// it, only the rest are computed; otherwise (a refresh changed the history) all of it is.
    /// </summary>
    public GitGraphLayout Extend(IReadOnlyList<GitGraphCommit> commits, CancellationToken token = default)
    {
        var continues = commits.Count >= _ids.Length;
        for (var index = 0; continues && index < _ids.Length; index++) continues = string.Equals(_ids[index], commits[index].Id, StringComparison.Ordinal);
        if (continues && commits.Count == _ids.Length) return this;
        var lanes = continues ? _lanes.Clone() : new GitGraphLanes();
        var rows = continues ? new Dictionary<string, GitGraphRow>(_rows, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        var width = continues ? Width : 0;
        for (var index = continues ? _ids.Length : 0; index < commits.Count; index++)
        {
            if ((index & 255) == 0) token.ThrowIfCancellationRequested();
            var row = lanes.Add(commits[index]);
            rows.TryAdd(commits[index].Id, row);
            width = Math.Max(width, row.Width);
        }
        return new(lanes, [.. commits.Select(commit => commit.Id)], rows, width);
    }
}
