using System.Text;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.StickyScopes;

namespace WpfStudio.Core.Tests;

public sealed class StickyScopeTests
{
    private const double Row = 10;

    private static (int Header, int End)[] Ranges(StickyScopeList list) => Enumerable.Range(0, list.Count).Select(i => (list[i].HeaderLine, list[i].EndLine)).ToArray();

    private static string Lines(params string[] lines) => string.Join("\r\n", lines);

    /// <summary>The header lines pinned with the view's top edge on <paramref name="line"/> (1-based, fractions part-way down it).</summary>
    private static (int[] Headers, double Shift) Pinned(StickyScopeList list, double line, int maximum = StickyScopeList.DefaultRows, int lineCount = 1000)
    {
        Span<int> rows = stackalloc int[StickyScopeList.MaximumRows];
        int count = list.Pin(new UniformViewport(Row, lineCount), (line - 1) * Row, Row, maximum, rows, out var shift);
        return (rows[..count].ToArray().Select(index => list[index].HeaderLine).ToArray(), Math.Round(shift, 6));
    }

    private static void Expect(int[] headers, double shift, (int[] Headers, double Shift) pinned)
    {
        Assert.Equal(headers, pinned.Headers);
        Assert.Equal(shift, pinned.Shift);
    }

    private static StickyScopeList Scopes(params (int Header, int End)[] ranges) => StickyScopeList.Build([.. ranges]);

    // ------------------------------------------------------------------ C#
    [Fact]
    public void CSharpScopesAreTheBlocksThatNameSomething()
    {
        var text = Lines(
            "using System;",                         // 1
            "",                                      // 2
            "namespace Demo",                        // 3
            "{",                                     // 4
            "    [Serializable]",                    // 5
            "    public partial class Outer<T>",     // 6
            "        where T : class",               // 7
            "    {",                                 // 8
            "        public int Value => 42;",       // 9
            "",                                      // 10
            "        #region Helpers",               // 11
            "        public void Save(",             // 12
            "            string path,",              // 13
            "            int count)",                // 14
            "        {",                             // 15
            "            if (count > 0) {",          // 16
            "                Write(path);",          // 17
            "            } else {",                  // 18
            "                Skip();",               // 19
            "            }",                         // 20
            "        }",                             // 21
            "        #endregion",                    // 22
            "",                                      // 23
            "        private sealed class Inner",    // 24
            "        {",                             // 25
            "            void Run() { var s = \"{\"; }", // 26
            "        }",                             // 27
            "    }",                                 // 28
            "}");                                    // 29
        var list = CSharpStickyScopes.Build(text);
        // The class is headed by its declaration, not its attribute or constraint; the method by its name, not its last parameter.
        Assert.Equal([(3, 29), (6, 28), (11, 22), (12, 21), (16, 18), (18, 20), (24, 27)], Ranges(list));
        Assert.Equal([-1, 0, 1, 2, 3, 3, 1], Enumerable.Range(0, list.Count).Select(i => list[i].Parent));
    }

    [Fact]
    public void AFileScopedNamespaceTakesNoPinnedLine()
    {
        var list = CSharpStickyScopes.Build(Lines("namespace Demo;", "", "public class A", "{", "    void M()", "    {", "    }", "}"));
        Assert.Equal([(3, 8), (5, 7)], Ranges(list));
        Assert.Equal(-1, list[0].Parent);
    }

    [Fact]
    public void AttributesAboveADeclarationAreNotItsHeader()
    {
        var list = CSharpStickyScopes.Build(Lines("class A", "{", "    [Fact]", "    [Trait(\"Area\", \"Editor\")]", "    public void Test()", "    {", "        Run();", "    }", "}"));
        Assert.Equal([(1, 9), (5, 8)], Ranges(list));
    }

    [Fact]
    public void CommentsDocumentationUsingsAndOneLineMembersAreNotScopes()
    {
        var list = CSharpStickyScopes.Build(Lines(
            "using System;", "using System.IO;", "", "/* a comment", "   over lines */", "class A", "{",
            "    /// <summary>Says hello.</summary>", "    /// <returns>Hello.</returns>", "    string Hello() => \"hello\";",
            "    int Count { get; set; }", "    void M() { Run(); }", "    string Text = \"}\";", "}"));
        Assert.Equal([(6, 14)], Ranges(list));
    }

    [Fact]
    public void ABaseListOnItsOwnLineBelongsToTheTypeHeader()
    {
        var list = CSharpStickyScopes.Build(Lines("public sealed class View(", "    string name,", "    int size) : Base(name)", "    , IDisposable", "{", "    void M() { }", "}"));
        // The ", IDisposable" line does not end its header; the parameter lines lead back to the class keyword.
        Assert.Equal([(1, 7)], Ranges(list));
        var classic = CSharpStickyScopes.Build(Lines("public sealed class View(", "    string name,", "    int size)", "    : Base(name)", "{", "    void M()", "    {", "    }", "}"));
        Assert.Equal([(1, 9), (6, 8)], Ranges(classic));
    }

    [Fact]
    public void FoldingAndStickyScrollReadOneTextOnce()
    {
        var text = Lines("class A", "{", "    void M()", "    {", "    }", "}");
        Assert.Same(CSharpFoldingCache.Find(text), CSharpFoldingCache.Find(text));
        Assert.Equal(CSharpFolding.Find(text), CSharpFoldingCache.Find(text));
    }

    // ------------------------------------------------------------------ XAML
    [Fact]
    public void XamlScopesAreElementsOverSeveralLines()
    {
        var list = XamlStickyScopes.Build(Lines(
            "<Window x:Class=\"Demo.Main\"",                                      // 1
            "        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">", // 2
            "  <!-- <Grid>",                                                      // 3
            "       not an element -->",                                          // 4
            "  <Grid>",                                                           // 5
            "    <TextBlock Text=\"a &lt; b\" />",                                // 6
            "    <Button",                                                        // 7
            "        Content=\"Go\" />",                                          // 8
            "    <![CDATA[ <Fake>",                                               // 9
            "    ]]>",                                                            // 10
            "    <StackPanel>",                                                   // 11
            "      <TextBlock Text=\"x > y\" />",                                 // 12
            "    </StackPanel>",                                                  // 13
            "  </Grid>",                                                          // 14
            "</Window>"));                                                        // 15
        Assert.Equal([(1, 15), (5, 14), (7, 8), (11, 13)], Ranges(list));
        Assert.Equal([-1, 0, 1, 1], Enumerable.Range(0, list.Count).Select(i => list[i].Parent));
    }

    [Fact]
    public void XamlBrokenWhileTypingStillNests()
    {
        // An unclosed quote: the Button tag ends at the next "<", and stays open until the Grid closes around it.
        var list = XamlStickyScopes.Build(Lines(
            "<Window>", "  <Grid>", "    <Button Content=\"Go", "    <StackPanel>", "      <TextBlock />", "    </StackPanel>", "  </Grid>", "</Window>"));
        Assert.Equal([(1, 8), (2, 7), (3, 7), (4, 6)], Ranges(list));
    }

    [Fact]
    public void XamlLeftOpenRunsToTheEnd()
    {
        Assert.Equal([(1, 5), (2, 5), (3, 5)], Ranges(XamlStickyScopes.Build(Lines("<Window>", "  <Grid>", "    <Border>", "      <TextBlock />", "      <Te"))));
        // A stray closing tag, a lone "<" and a processing instruction change nothing.
        Assert.Equal([(4, 5)], Ranges(XamlStickyScopes.Build(Lines("<?xml version=\"1.0\"?>", "</Grid>", "< ", "<Window>", "</Window>"))));
    }

    [Fact]
    public void XamlUnterminatedCommentHidesTheRest()
    {
        Assert.Empty(Ranges(XamlStickyScopes.Build(Lines("<!-- <Window>", "  <Grid>", "  </Grid>", "</Window>"))));
    }

    // ------------------------------------------------------------------ Pinning
    // A(1-100) holds B(10-50), which holds C(20-40); D(60-90) follows B in A.
    private static readonly StickyScopeList Nested = Scopes((1, 100), (10, 50), (20, 40), (60, 90));

    [Fact]
    public void NothingIsPinnedAtTheTop() => Assert.Empty(Pinned(Nested, 1).Headers);

    [Theory]
    [InlineData(2, new[] { 1 })]
    [InlineData(9, new[] { 1 })]         // B's header is the line just below the strip: nothing to pin for it yet.
    [InlineData(10, new[] { 1, 10 })]    // B's header is behind the strip's first row.
    [InlineData(11, new[] { 1, 10 })]
    [InlineData(25, new[] { 1, 10, 20 })]
    [InlineData(45, new[] { 1, 10 })]
    [InlineData(65, new[] { 1, 60 })]
    [InlineData(99, new[] { 1 })]
    public void TheScopesAroundTheTopAreStacked(double line, int[] headers) => Assert.Equal(headers, Pinned(Nested, line).Headers);

    [Fact]
    public void TheLastPinnedLineIsPushedUpByTheEndOfItsScope()
    {
        // C ends on line 40. With the top on line 38, C's row covers line 40 exactly; a little further and line 41 pushes it up.
        Expect([1, 10, 20], 0, Pinned(Nested, 38));
        Expect([1, 10, 20], 5, Pinned(Nested, 38.5));
        Expect([1, 10, 20], 9.9, Pinned(Nested, 38.99));
        Expect([1, 10], 0, Pinned(Nested, 39));
        // B ends on line 50, under its row (the second) when the top is on line 49.
        Expect([1, 10], 0, Pinned(Nested, 48.3));
        Expect([1, 10], 0, Pinned(Nested, 49));
        Expect([1, 10], 3, Pinned(Nested, 49.3));
        Expect([1], 0, Pinned(Nested, 50));
    }

    [Fact]
    public void ScopesEndingOnTheSameLineLeaveOneAfterTheOther()
    {
        var list = Scopes((1, 30), (2, 30));
        Expect([1, 2], 0, Pinned(list, 28.5));
        Expect([1, 2], 5, Pinned(list, 29.5));
        Expect([1], 0, Pinned(list, 30));
        Expect([1], 5, Pinned(list, 30.5));
        Assert.Empty(Pinned(list, 31).Headers);
    }

    [Fact]
    public void TheMaximumKeepsTheInnermostScopes()
    {
        // Eight scopes, each inside the one before: (1-100), (2-99) ... (8-93).
        var deep = Scopes([.. Enumerable.Range(1, 8).Select(i => (i, 101 - i))]);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], Pinned(deep, 20, maximum: 10).Headers);
        Assert.Equal([4, 5, 6, 7, 8], Pinned(deep, 20).Headers);
        Assert.Equal([8], Pinned(deep, 20, maximum: 1).Headers);
        // Near the top, the innermost header still shows below a five-line strip, so the strip stops one scope short of it.
        Assert.Equal([3, 4, 5, 6, 7], Pinned(deep, 3).Headers);
        Assert.Equal([3, 4], Pinned(deep, 3, maximum: 2).Headers);
    }

    [Fact]
    public void VariableLineHeightsAreTakenFromTheView()
    {
        // Line 5 is three rows tall (wrapped, or a folded block's pill): the top on its middle is still inside it.
        var view = new TallLineViewport(5, 3);
        var list = Scopes((1, 20), (4, 10));
        Span<int> rows = stackalloc int[StickyScopeList.MaximumRows];
        int count = list.Pin(view, 55, Row, 5, rows, out var shift);
        Assert.Equal([1, 4], rows[..count].ToArray().Select(index => list[index].HeaderLine));
        Assert.Equal(0, shift);
    }

    [Fact]
    public void BuildingDropsOneLineRangesDuplicateHeadersAndOverlaps()
    {
        var list = Scopes((5, 5), (1, 10), (1, 4), (2, 12), (3, 6));
        // (5,5) is one line; (1,4) shares (1,10)'s header; (2,12) leaves (1,10) half-way.
        Assert.Equal([(1, 10), (3, 6)], Ranges(list));
        Assert.Equal(0, list[1].Parent);
    }

    // ------------------------------------------------------------------ Work done on a large file
    [Fact]
    public void ALargeFileIsCheapToBuildAndToScroll()
    {
        // 20,000 lines: a namespace and a class around 1,999 methods of ten lines with an if block each.
        var source = new StringBuilder("namespace Big\n{\n    public class Generated\n    {\n");
        for (int method = 0; method < 1999; method++)
            source.Append("        public void M").Append(method).Append("(int value)\n        {\n            if (value > 0)\n            {\n                Run(value);\n                Run(value);\n            }\n            Run(value);\n        }\n\n");
        source.Append("    }\n}\n");
        var text = source.ToString();
        var lines = new LineStarts(text);
        Assert.InRange(lines.Count, 19_990, 20_010);

        var list = CSharpStickyScopes.Build(text);
        Assert.Equal(2 + 1999 * 2, list.Count);
        // Each scope is pushed and popped once.
        Assert.InRange(list.BuildVisits, list.Count, 2 * list.Count);

        // Every scroll position costs a binary search and a short walk up the nesting, however far down the file.
        Span<int> rows = stackalloc int[StickyScopeList.MaximumRows];
        int most = 0;
        for (int line = 2; line < lines.Count; line += 7)
        {
            list.Pin(new UniformViewport(Row, lines.Count), (line - 1) * Row + 3, Row, StickyScopeList.DefaultRows, rows, out _);
            most = Math.Max(most, list.Visits);
        }
        // About a dozen steps of binary search for each row, of which there are at most four here, and one more to find none.
        Assert.InRange(most, 1, 100);

        var xaml = new StringBuilder("<Window>\n  <StackPanel>\n");
        for (int item = 0; item < 4000; item++) xaml.Append("    <Border>\n      <TextBlock Text=\"Item ").Append(item).Append("\" />\n    </Border>\n    <!-- spacer -->\n    <Separator />\n");
        xaml.Append("  </StackPanel>\n</Window>\n");
        var markup = XamlStickyScopes.Build(xaml.ToString());
        Assert.Equal(2 + 4000, markup.Count);
        Assert.InRange(markup.BuildVisits, markup.Count, 2 * markup.Count);
    }

    // ------------------------------------------------------------------ Settings
    [Fact]
    public async Task SettingsRoundTripAndOutOfRangeValuesAreBroughtIn()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfstudio-sticky-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StickyScrollSettingsStore(directory);
            Assert.Equal(new StickyScrollSettings(), await store.LoadAsync());
            await store.SaveAsync(new() { Enabled = false, MaximumLines = 3 });
            Assert.Equal(new StickyScrollSettings { Enabled = false, MaximumLines = 3 }, await store.LoadAsync());
            await File.WriteAllTextAsync(store.Path, "{ \"Enabled\": true, \"MaximumLines\": 40 }");
            Assert.Equal(StickyScopeList.MaximumRows, (await store.LoadAsync()).MaximumLines);
            await File.WriteAllTextAsync(store.Path, "not json");
            Assert.Equal(new StickyScrollSettings(), await store.LoadAsync());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    /// <summary>Lines of one row each, except one taller line.</summary>
    private readonly record struct TallLineViewport(int TallLine, int Rows) : IStickyViewport
    {
        private double Top(int line) => (line - 1) * Row + (line > TallLine ? (Rows - 1) * Row : 0);

        public int LineAt(double y)
        {
            int line = 1;
            while (Top(line + 1) <= y) line++;
            return line;
        }

        public double LineBottom(int line) => Top(line + 1);
    }
}
