using System.Text.RegularExpressions;
using WpfStudio.Core.Text.RegexWorkbench;

namespace WpfStudio.Core.Tests.RegexWorkbench;

/// <summary>Evaluating a pattern against sample text: matches and groups, errors, limits, the timeout and cancellation.</summary>
public sealed class RegexWorkbenchEvaluatorTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    [Fact]
    public void MatchesListTheirGroupsByNumberAndNameWithEveryCapture()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new(@"(?<year>\d{4})-(\d\d)(?:-(\w))*", RegexOptions.None, "on 2024-05-a-b and 1999-12", Generous), CancellationToken.None);
        Assert.Null(result.Error);
        Assert.Null(result.Problem);
        Assert.Equal(2, result.Matches.Count);
        var first = result.Matches[0];
        Assert.Equal((1, 3, 11, "2024-05-a-b"), (first.Number, first.Index, first.Length, first.Value));
        // Unnamed groups are numbered first, as the engine numbers them.
        Assert.Equal(["1", "2", "year (3)"], first.Groups.Select(group => group.Label));
        Assert.Equal("05", first.Groups[0].Value);
        Assert.Equal(["a", "b"], first.Groups[1].Captures.Select(capture => capture.Value));
        Assert.Equal("2024", first.Groups[2].Value);
        var second = result.Matches[1];
        Assert.False(second.Groups[1].Success);
        Assert.Empty(second.Groups[1].Captures);
        Assert.StartsWith("2 matches in ", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvalidPatternGivesTheEnginesMessageAndWhereItIs()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new("ab(c", RegexOptions.None, "abc", Generous), CancellationToken.None);
        Assert.NotNull(result.Error);
        Assert.Equal(4, result.Error.Offset);
        Assert.Contains("Not enough )'s", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(result.Matches);
        Assert.Equal("", result.Summary);
        Assert.Equal(3, RegexWorkbenchEvaluator.Validate("a[b", RegexOptions.None)!.Offset);
        Assert.Null(RegexWorkbenchEvaluator.Validate("a[b]", RegexOptions.None));
    }

    [Fact]
    public void CatastrophicBacktrackingTimesOutAndSaysSo()
    {
        var sample = new string('a', 40) + "!";
        var result = RegexWorkbenchEvaluator.Evaluate(new("^(a+)+$", RegexOptions.None, sample, TimeSpan.FromMilliseconds(200)), CancellationToken.None);
        Assert.True(result.TimedOut);
        Assert.Null(result.Error);
        Assert.StartsWith("Timed out after 0.2 s: catastrophic backtracking is likely.", result.Problem, StringComparison.Ordinal);
        Assert.Equal(["0.5 s", "2 s", "10 s"], new[] { 0.5, 2, 10 }.Select(seconds => RegexWorkbenchEvaluator.Describe(TimeSpan.FromSeconds(seconds))));
        // The same pattern finishes at once without backtracking.
        var linear = RegexWorkbenchEvaluator.Evaluate(new("^(a+)+$", RegexOptions.NonBacktracking, sample, TimeSpan.FromMilliseconds(200)), CancellationToken.None);
        Assert.False(linear.TimedOut);
        Assert.Empty(linear.Matches);
    }

    [Fact]
    public async Task ANewerRequestCancelsTheOlderOneBetweenMatches()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RegexWorkbenchEvaluator.EvaluateAsync(new("a", RegexOptions.None, new string('a', 5000), Generous), cancel.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => RegexWorkbenchEvaluator.Evaluate(new("a", RegexOptions.None, "aaa", Generous), cancel.Token));
    }

    [Fact]
    public void SampleTextOverOneMegabyteIsRefused()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new("a", RegexOptions.None, new string('a', RegexWorkbenchEvaluator.MaxSampleLength + 1), Generous), CancellationToken.None);
        Assert.StartsWith("The sample text is longer than 1 MB", result.Problem, StringComparison.Ordinal);
        Assert.Empty(result.Matches);
        Assert.Null(RegexWorkbenchEvaluator.Evaluate(new RegexWorkbenchRequest("b", RegexOptions.None, new string('a', RegexWorkbenchEvaluator.MaxSampleLength), Generous), CancellationToken.None).Problem);
    }

    [Fact]
    public void MoreThanAThousandMatchesListTheFirstThousand()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new("a", RegexOptions.None, new string('a', 1500), Generous), CancellationToken.None);
        Assert.Equal(RegexWorkbenchEvaluator.MaxListedMatches, result.Matches.Count);
        Assert.True(result.MoreMatches);
        Assert.Equal("More than 1,000 matches: the first 1,000 are listed", result.Summary);
        var exactly = RegexWorkbenchEvaluator.Evaluate(new("a", RegexOptions.None, new string('a', 1000), Generous), CancellationToken.None);
        Assert.False(exactly.MoreMatches);
        Assert.StartsWith("1,000 matches in ", exactly.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplaceAndSplitUseTheSameEngine()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new(@"(?<d>\d+)", RegexOptions.None, "a1b22c", Generous, "[${d}|$1|$&]", Split: true), CancellationToken.None);
        Assert.Equal("a[1|1|1]b[22|22|22]c", result.ReplaceResult);
        // Split includes captured groups, as Regex.Split does.
        Assert.Equal(["a", "1", "b", "22", "c"], result.SplitPieces);
        var none = RegexWorkbenchEvaluator.Evaluate(new("x", RegexOptions.None, "abc", Generous), CancellationToken.None);
        Assert.Null(none.ReplaceResult);
        Assert.Null(none.SplitPieces);
        Assert.StartsWith("No matches", none.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void LongValuesAreShortenedAndLineBreaksShown()
    {
        Assert.Equal("a\\r\\nb\\tc", RegexWorkbenchEvaluator.Shorten("a\r\nb\tc"));
        var shortened = RegexWorkbenchEvaluator.Shorten(new string('x', 500));
        Assert.Equal(RegexWorkbenchEvaluator.MaxShownValue + 1, shortened.Length);
        Assert.EndsWith("…", shortened, StringComparison.Ordinal);
    }

    [Fact]
    public void RightToLeftListsMatchesFromTheEnd()
    {
        var result = RegexWorkbenchEvaluator.Evaluate(new(@"\d", RegexOptions.RightToLeft, "1a2", Generous), CancellationToken.None);
        Assert.Equal(["2", "1"], result.Matches.Select(match => match.Value));
    }

    [Fact]
    public void AReplacementThatWouldGrowWithoutBoundIsStoppedAndSaysSo()
    {
        // $_ repeats the whole sample for every match: 2,000 matches of 2,000 characters is 4 million characters.
        var sample = new string('a', 2000);
        var result = RegexWorkbenchEvaluator.Evaluate(new("a", RegexOptions.None, sample, Generous, "$_"), CancellationToken.None);
        Assert.Equal("", result.ReplaceResult);
        Assert.NotNull(result.Problem);
        Assert.Contains("longer than 1,048,576 characters", result.Problem, StringComparison.Ordinal);
        Assert.Equal(1000, result.Matches.Count);
        Assert.True(result.MoreMatches);
    }

    [Theory]
    [InlineData(RegexOptions.None)]
    [InlineData(RegexOptions.RightToLeft)]
    public void AReplacementUnderTheLimitIsWhatRegexReplaceGives(RegexOptions options)
    {
        var regex = new Regex(@"(\w)(\d*)", options);
        var sample = "a1 b22 c 333";
        var result = RegexWorkbenchEvaluator.Evaluate(new(regex.ToString(), options, sample, Generous, "<$2$1|$`>"), CancellationToken.None);
        Assert.Null(result.Problem);
        Assert.Equal(regex.Replace(sample, "<$2$1|$`>"), result.ReplaceResult);
    }

    [Fact]
    public void ACancelledReplacementStopsBetweenMatches()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => RegexWorkbenchEvaluator.Replace(new Regex("a"), "aaa", "b", source.Token));
    }
}
