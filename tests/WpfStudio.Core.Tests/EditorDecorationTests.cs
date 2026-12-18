using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class EditorDecorationTests
{
    [Theory]
    [InlineData(10, 4, 20, 0, 3, 10)]   // change after the range
    [InlineData(10, 4, 14, 0, 3, 10)]   // typing right after the range leaves it alone
    [InlineData(10, 4, 2, 1, 5, 14)]    // change before the range shifts it
    [InlineData(10, 4, 10, 0, 2, 12)]   // inserting at its start moves it
    public void RangesShiftAroundChanges(int start, int length, int offset, int removed, int inserted, int expectedStart)
    {
        Assert.Equal((expectedStart, length), DecorationOffsets.MapRange(start, length, offset, removed, inserted));
    }

    [Theory]
    [InlineData(12, 0, 1)]
    [InlineData(8, 4, 0)]
    [InlineData(13, 2, 0)]
    public void RangesTouchedByAChangeAreDropped(int offset, int removed, int inserted)
    {
        Assert.Null(DecorationOffsets.MapRange(10, 4, offset, removed, inserted));
    }

    [Fact]
    public void PointsFollowTheTextAfterThem()
    {
        Assert.Equal(5, DecorationOffsets.MapPoint(5, 9, 1, 0));
        Assert.Equal(13, DecorationOffsets.MapPoint(10, 10, 0, 3));
        Assert.Equal(8, DecorationOffsets.MapPoint(10, 4, 2, 0));
        Assert.Null(DecorationOffsets.MapPoint(10, 8, 4, 0));
    }

    [Fact]
    public void CSharpFoldsBlocksRegionsUsingsAndComments()
    {
        // The literal's line endings are whatever this file was checked out with, so they are set here.
        var text = """"
            using System;
            using System.Linq;

            namespace App;

            #region Model
            /// <summary>A customer.</summary>
            /// <remarks>Persisted.</remarks>
            public class Customer
            {
                /* multi
                   line */
                public string Name { get; set; } = "{ not a block }";
                public string Raw = """{ "a": 1 }""";
                char Brace = '{';
                public void Save() { }
                public void Load()
                {
                    var path = @"C:\{dir}\";
                    var text = $"{Name} }} {{";
                }
            }
            #endregion
            """".ReplaceLineEndings("\n");
        var regions = CSharpFolding.Find(text);
        string Folded(FoldRegion region) => text[region.Start..region.End];
        Assert.Contains(regions, r => r.Title == "using …" && Folded(r) == "using System;\nusing System.Linq;");
        Assert.Contains(regions, r => r.Title == "Model" && Folded(r).StartsWith("#region Model", StringComparison.Ordinal) && Folded(r).EndsWith("#endregion", StringComparison.Ordinal));
        Assert.Contains(regions, r => r.Title == "/// A customer. …");
        Assert.Contains(regions, r => r.Title == "/* … */");
        var blocks = regions.Where(r => r.Title == "{ … }").Select(Folded).ToArray();
        Assert.Equal(2, blocks.Length); // The class and Load(); single-line and literal braces are ignored.
        // A brace on its own line folds from the end of its declaration line.
        Assert.StartsWith("\n{\n    /* multi", blocks[0]);
        Assert.Equal("public class Customer", text[..regions.First(r => r.Title == "{ … }").Start].Split('\n')[^1].TrimStart());
        Assert.EndsWith("}", blocks[1]);
        Assert.Equal(regions.OrderBy(r => r.Start), regions);

        // Windows line endings fold the same regions, and none begins or ends inside a line break.
        var windows = text.ReplaceLineEndings("\r\n");
        var windowsRegions = CSharpFolding.Find(windows);
        Assert.Equal(regions.Select(r => r.Title), windowsRegions.Select(r => r.Title));
        Assert.Equal(regions.Select(Folded), windowsRegions.Select(r => windows[r.Start..r.End].ReplaceLineEndings("\n")));
    }

    [Fact]
    public void UnbalancedBracesDoNotThrow()
    {
        Assert.Empty(CSharpFolding.Find("class C {\n void M() {\n"));
        Assert.Empty(CSharpFolding.Find("}\n}\n"));
    }
}

public sealed class SolutionFoldingTests
{
    private const string Solution = """
        Microsoft Visual Studio Solution File, Format Version 12.00
        Project("{A}") = "App", "App.csproj", "{1}"
        EndProject
        Project("{A}") = "Tests", "Tests.csproj", "{2}"
        	ProjectSection(ProjectDependencies) = postProject
        		{1} = {1}
        	EndProjectSection
        EndProject
        Global
        	GlobalSection(SolutionConfigurationPlatforms) = preSolution
        		Debug|Any CPU = Debug|Any CPU
        	EndGlobalSection
        EndGlobal
        """;

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ProjectsWithSectionsTheGlobalBlockAndItsSectionsFold(string lineBreak)
    {
        var text = Solution.ReplaceLineEndings(lineBreak);
        var regions = SolutionFolding.Find(text);
        string LineOf(int offset) => text[..offset].Split(lineBreak)[^1].Trim();
        Assert.Equal(["Project(\"{A}\") = \"Tests\", \"Tests.csproj\", \"{2}\"", "ProjectSection(ProjectDependencies) = postProject", "Global", "GlobalSection(SolutionConfigurationPlatforms) = preSolution"],
            regions.Select(region => LineOf(region.Start)));
        Assert.Equal(["EndProject", "EndProjectSection", "EndGlobal", "EndGlobalSection"], regions.Select(region => LineOf(region.End)));
    }

    [Fact]
    public void ABrokenFileFoldsWhatIsWholeInIt()
    {
        Assert.Empty(SolutionFolding.Find(""));
        Assert.Empty(SolutionFolding.Find("EndProject\nEndGlobal\nGlobal\n\n"));
        // The section is never closed, the block around it is.
        Assert.Equal(6, Assert.Single(SolutionFolding.Find("Global\n\tGlobalSection(A) = preSolution\n\t\ta = b\nEndGlobal\n")).Start);
    }
}

public sealed class ShiftingRangesTests
{
    [Fact]
    public void AnEditMovesEachRangeAsMappingItAloneWouldAndDropsTheOnesItTouches()
    {
        var random = new Random(7);
        for (var round = 0; round < 200; round++)
        {
            var expected = new List<(int Start, int Length, string Value)>();
            for (int index = 0, position = 0; index < 40; index++)
            {
                position += random.Next(1, 6); // Distinct starts, so the order has one answer.
                var length = random.Next(0, 5);
                expected.Add((position, length, "v" + index));
                position += length;
            }
            var ranges = new ShiftingRanges<string>();
            ranges.Set(expected.AsEnumerable().Reverse());
            for (var edit = 0; edit < 12; edit++)
            {
                int offset = random.Next(0, 220), removed = random.Next(0, 9), inserted = random.Next(0, 9);
                ranges.Shift(offset, removed, inserted);
                expected = expected.Select(range => (Mapped: DecorationOffsets.MapRange(range.Start, range.Length, offset, removed, inserted), range.Value))
                    .Where(range => range.Mapped is not null).Select(range => (range.Mapped!.Value.Start, range.Mapped.Value.Length, range.Value)).ToList();
                Assert.Equal(expected, Enumerable.Range(0, ranges.Count).Select(index => ranges[index]));
            }
        }
    }

    [Fact]
    public void TheFirstRangeStartingAtAPositionIsFoundAndTheEndIsTheCount()
    {
        var ranges = new ShiftingRanges<int>();
        Assert.Equal(0, ranges.FirstStartingAt(5));
        ranges.Set([(10, 2, 1), (4, 3, 0), (20, 1, 2)]);
        Assert.Equal(0, ranges.FirstStartingAt(0));
        Assert.Equal(1, ranges.FirstStartingAt(5));
        Assert.Equal(1, ranges.FirstStartingAt(10));
        Assert.Equal(3, ranges.FirstStartingAt(21));
        ranges.Shift(0, 30, 0);
        Assert.Equal(0, ranges.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => ranges[0]);
    }
}

public sealed class WhitespaceCleanupTests
{
    [Fact]
    public void TrimsTrailingWhitespaceAndAddsAFinalLineBreakInTheFilesStyle()
    {
        const string text = "class C  \r\n{\t\r\n    int x; \r\n}";
        var edits = WhitespaceCleanup.Edits(text, ".cs", trimTrailingWhitespace: true, ensureFinalNewline: true);
        Assert.Equal("class C\r\n{\r\n    int x;\r\n}\r\n", WhitespaceCleanup.Apply(text, edits));
        Assert.Equal("a\nb\n", WhitespaceCleanup.Apply("a\nb", WhitespaceCleanup.Edits("a\nb", ".cs", true, true)));
        Assert.Empty(WhitespaceCleanup.Edits("tidy\n", ".cs", true, true));
        Assert.Empty(WhitespaceCleanup.Edits("", ".cs", true, true));
    }

    [Theory]
    [InlineData(".md", "two spaces break a line  \nlike this\n")]
    [InlineData(".markdown", "two spaces break a line  \nlike this\n")]
    [InlineData(".tsv", "a\tb\t\n1\t\t\n")]
    [InlineData(".csv", "a,b \n")]
    public void WhitespaceThatMeansSomethingStays(string extension, string text) => Assert.Empty(WhitespaceCleanup.Edits(text, extension, trimTrailingWhitespace: true, ensureFinalNewline: true));

    [Fact]
    public void ALastLineOfOnlyWhitespaceIsTrimmedWithoutAddingASecondLineBreak()
    {
        static string Tidy(string text) => WhitespaceCleanup.Apply(text, WhitespaceCleanup.Edits(text, ".cs", trimTrailingWhitespace: true, ensureFinalNewline: true));
        Assert.Equal("}\n", Tidy("}\n    "));
        Assert.Equal("}\r\n", Tidy("}\r\n\t"));
        Assert.Equal("", Tidy("  \t"));
        // Without trimming, the spaces stay and are a last line of their own, which still needs its line break.
        Assert.Equal("}\n    \n", WhitespaceCleanup.Apply("}\n    ", WhitespaceCleanup.Edits("}\n    ", ".cs", trimTrailingWhitespace: false, ensureFinalNewline: true)));
    }

    [Fact]
    public void ApplyHandlesEditsInAnyOrderAndAtBothEndsOfTheText()
    {
        Assert.Equal("text", WhitespaceCleanup.Apply("text", []));
        Assert.Equal("", WhitespaceCleanup.Apply("  ", [new(0, 2, "")]));
        Assert.Equal("Xa-Y-c\n", WhitespaceCleanup.Apply("  abc", [new(5, 0, "\n"), new(3, 1, "-Y-"), new(0, 2, "X")]));
    }

    [Fact]
    public void ApplyMatchesReplacingEachEditFromTheEnd()
    {
        var text = string.Concat(Enumerable.Range(0, 2000).Select(line => "line " + line + new string(' ', line % 4) + (line % 3 == 0 ? "\r\n" : "\n"))) + "last  ";
        var edits = WhitespaceCleanup.Edits(text, ".cs", trimTrailingWhitespace: true, ensureFinalNewline: true);
        Assert.NotEmpty(edits);
        var expected = edits.OrderByDescending(edit => edit.Start).Aggregate(text, (current, edit) => current.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text));
        Assert.Equal(expected, WhitespaceCleanup.Apply(text, edits));
    }

    [Fact]
    public void MarkdownKeepsTrailingSpacesAndEachOptionIsIndependent()
    {
        Assert.Empty(WhitespaceCleanup.Edits("line  \nnext", ".md", trimTrailingWhitespace: true, ensureFinalNewline: false));
        Assert.Equal("x \n", WhitespaceCleanup.Apply("x ", WhitespaceCleanup.Edits("x ", ".cs", trimTrailingWhitespace: false, ensureFinalNewline: true)));
        Assert.Equal("x", WhitespaceCleanup.Apply("x ", WhitespaceCleanup.Edits("x ", ".cs", trimTrailingWhitespace: true, ensureFinalNewline: false)));
    }
}
