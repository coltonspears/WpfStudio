namespace WpfStudio.Api.Testing;

/// <summary>Which rows of a data file a run sends: a range, and optionally only the rows that failed in the run before.</summary>
public static class ApiDataRunRows
{
    /// <summary>
    /// The indexes of rows <paramref name="from"/> to <paramref name="to"/>, counted from 1 as people count them and both
    /// included, kept within the file; of those only the ones in <paramref name="only"/> when it is given. Empty when the
    /// range is backwards.
    /// </summary>
    public static IReadOnlyList<int> Select(int count, int from, int to, IReadOnlyCollection<int>? only = null)
    {
        if (count <= 0) return [];
        from = Math.Clamp(from, 1, count);
        to = Math.Clamp(to, 1, count);
        if (to < from) return [];
        var range = Enumerable.Range(from - 1, to - from + 1);
        if (only is not null) range = range.Where(new HashSet<int>(only).Contains);
        return range.ToArray();
    }

    /// <summary>The indexes of the rows where a request failed a test or could not be sent, in file order.</summary>
    public static IReadOnlyList<int> Failed(RunReport report) =>
        report.Results.Where(result => result.Outcome != RunOutcome.Passed).Select(result => result.DataRowIndex).OfType<int>().Distinct().Order().ToArray();
}
