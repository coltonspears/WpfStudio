using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class TextDiffTests
{
    [Fact]
    public void ACancelledComparisonStopsInsteadOfFinishing()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => TextDiff.Compute("a\nb\n", "c\nd\n", cancellationToken: cancelled.Token));
    }

    [Fact]
    public void IdenticalTextAndLineEndingOnlyDifferencesHaveNoChanges()
    {
        Assert.True(TextDiff.Compute("a\nb\n", "a\nb\n").IsIdentical);
        var endings = TextDiff.Compute("a\r\nb\r\n", "a\nb");
        Assert.True(endings.IsIdentical);
        Assert.Equal(2, endings.Rows.Count);
        Assert.Equal(0, endings.AddedLines + endings.RemovedLines);
    }

    [Fact]
    public void WhiteSpaceCanBeLeftOutOfTheComparison()
    {
        const string before = "if (ready)\nRun(1,  2);\nreturn a;\n", after = "if (ready)\t\n    Run(1, 2);\n    return  b;\n\n";
        Assert.Equal(3, TextDiff.Compute(before, after).RemovedLines);
        var diff = TextDiff.Compute(before, after, ignoreWhitespace: true);
        Assert.Equal([DiffRowKind.Unchanged, DiffRowKind.Unchanged, DiffRowKind.Modified, DiffRowKind.Added], diff.Rows.Select(row => row.Kind));
        Assert.Equal(("Run(1,  2);", "    Run(1, 2);"), (diff.Rows[1].OldText, diff.Rows[1].NewText));
        // Only the word that changed is marked, not the indentation in front of it.
        var changed = diff.Rows[2];
        Assert.Equal("a", changed.OldText.Substring(changed.OldSpans[0].Start, changed.OldSpans[0].Length));
        var span = Assert.Single(changed.NewSpans);
        Assert.Equal("b", changed.NewText.Substring(span.Start, span.Length));
        // Words joined or taken apart are a change.
        Assert.False(TextDiff.Compute("a b", "ab", ignoreWhitespace: true).IsIdentical);
    }

    [Fact]
    public void InsertionKeepsSurroundingLineNumbersAligned()
    {
        var diff = TextDiff.Compute("class A\n{\n}\n", "class A\n{\n    int x;\n    int y;\n}\n");
        Assert.Equal(new[] { DiffRowKind.Unchanged, DiffRowKind.Unchanged, DiffRowKind.Added, DiffRowKind.Added, DiffRowKind.Unchanged },
            diff.Rows.Select(row => row.Kind));
        Assert.Equal((2, 0), (diff.AddedLines, diff.RemovedLines));
        Assert.Equal(new int?[] { 1, 2, null, null, 3 }, diff.Rows.Select(row => row.OldLine));
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, diff.Rows.Select(row => row.NewLine));
        Assert.Equal(new[] { 2 }, diff.ChangeBlocks);
        Assert.Equal("    int x;", diff.Rows[2].NewText);
    }

    [Fact]
    public void ModifiedLinesArePairedWithWordSpans()
    {
        var diff = TextDiff.Compute("public string Name { get; set; }\n", "public string FullName { get; set; }\n");
        var row = Assert.Single(diff.Rows);
        Assert.Equal(DiffRowKind.Modified, row.Kind);
        Assert.Equal((1, 1), (row.OldLine, row.NewLine));
        var oldSpan = Assert.Single(row.OldSpans);
        var newSpan = Assert.Single(row.NewSpans);
        Assert.Equal("Name", row.OldText.Substring(oldSpan.Start, oldSpan.Length));
        Assert.Equal("FullName", row.NewText.Substring(newSpan.Start, newSpan.Length));
        Assert.Equal((1, 1), (diff.AddedLines, diff.RemovedLines));
    }

    [Fact]
    public void DissimilarPairedLinesHaveNoNoisyWordSpans()
    {
        var diff = TextDiff.Compute("return total;\n", "throw new InvalidOperationException(message);\n");
        var row = Assert.Single(diff.Rows);
        Assert.Equal(DiffRowKind.Modified, row.Kind);
        Assert.Empty(row.OldSpans);
        Assert.Empty(row.NewSpans);
    }

    [Fact]
    public void UnequalChangeBlocksPairThenAddOrRemoveTheRest()
    {
        var diff = TextDiff.Compute("a\nold1\nold2\nold3\nz\n", "a\nnew1\nz\n");
        Assert.Equal(new[] { DiffRowKind.Unchanged, DiffRowKind.Modified, DiffRowKind.Removed, DiffRowKind.Removed, DiffRowKind.Unchanged },
            diff.Rows.Select(row => row.Kind));
        Assert.Equal((1, 3), (diff.AddedLines, diff.RemovedLines));
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, diff.Rows.Select(row => row.OldLine));
        Assert.Equal(new int?[] { 1, 2, null, null, 3 }, diff.Rows.Select(row => row.NewLine));
    }

    [Fact]
    public void NewAndDeletedFilesAreSingleSided()
    {
        var created = TextDiff.Compute("", "one\ntwo\n");
        Assert.All(created.Rows, row => Assert.Equal(DiffRowKind.Added, row.Kind));
        Assert.Equal(2, created.AddedLines);
        var deleted = TextDiff.Compute("one\ntwo", null);
        Assert.All(deleted.Rows, row => Assert.Equal(DiffRowKind.Removed, row.Kind));
        Assert.Equal(2, deleted.RemovedLines);
    }

    [Fact]
    public void HunksIncludeContextAndMergeNearbyBlocks()
    {
        var before = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"line {i}"));
        var lines = Enumerable.Range(1, 40).Select(i => $"line {i}").ToArray();
        lines[4] = "changed 5"; lines[8] = "changed 9"; lines[30] = "changed 31";
        var diff = TextDiff.Compute(before, string.Join("\n", lines));
        Assert.Equal(new[] { 4, 8, 30 }, diff.ChangeBlocks);
        // Blocks at rows 4 and 8 share context; row 30 is a separate hunk.
        Assert.Equal(new[] { new DiffHunk(1, 12), new DiffHunk(27, 34) }, diff.Hunks(3));
        Assert.Equal(new[] { new DiffHunk(4, 5), new DiffHunk(8, 9), new DiffHunk(30, 31) }, diff.Hunks(0));
    }

    [Fact]
    public void ExceedingTheSearchBudgetFallsBackToOneConsistentReplacement()
    {
        var before = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"a{i}"));
        var after = string.Join("\n", Enumerable.Range(0, 200).Select(i => i % 2 == 0 ? $"a{i}" : $"b{i}"));
        var exact = TextDiff.Compute(before, after);
        Assert.True(exact.IsExact);
        Assert.Equal((100, 100), (exact.AddedLines, exact.RemovedLines));
        var bounded = TextDiff.Compute(before, after, maxEditDistance: 10);
        Assert.False(bounded.IsExact);
        Assert.Equal(TextDiff.SplitLines(before), bounded.Rows.Where(row => row.OldLine is not null).Select(row => row.OldText));
        Assert.Equal(TextDiff.SplitLines(after), bounded.Rows.Where(row => row.NewLine is not null).Select(row => row.NewText));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("x", 1)]
    [InlineData("x\n", 1)]
    [InlineData("x\n\n", 2)]
    [InlineData("x\r\ny", 2)]
    [InlineData("x\ry", 2)]
    [InlineData("x\r", 1)]
    [InlineData("x\r\r\ny\n", 3)]
    [InlineData("\n", 1)]
    public void SplitLinesIgnoresOneFinalTerminator(string text, int count) => Assert.Equal(count, TextDiff.SplitLines(text).Length);

    [Fact]
    public void ABareCarriageReturnEndsALineAsItDoesInTheEditor()
    {
        Assert.Equal(["one", "two", "", "three"], TextDiff.SplitLines("one\rtwo\r\n\nthree\r"));
        // The change is on the editor's third line, not the second that counting line feeds alone would give.
        var change = Assert.Single(WpfStudio.Core.Git.LineChanges.Compute("a\rb\nc\n", "a\rb\nC\n"));
        Assert.Equal((3, 1), (change.StartLine, change.LineCount));
    }
}
