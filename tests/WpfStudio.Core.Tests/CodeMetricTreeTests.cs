using WpfStudio.Contracts;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Code metrics as the overlay shows them: the maintainability formula, its bands, adding up the tree, the attention
/// thresholds, the hotspot ranking and the text and CSV writers. Every expected number was worked out by hand.
/// </summary>
public sealed class CodeMetricTreeTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "CodeMetricShop");
    private static readonly string OrderFile = Path.Combine(Root, "src", "Order.cs");
    private static readonly string StoreFile = Path.Combine(Root, "src", "IStore.cs");

    // Coupled types: 0 List<T>, 1 Customer, 2 Stream, 3 Window.
    private static CodeMetricsResult Shop() => new(1, true, Path.Combine(Root, "Shop.csproj"), "Shop",
    [
        new("Shop.Orders", "Order", "Class", OrderFile, 3, 14, 1, Complexity: 1, SourceLines: 30, ExecutableLines: 2, Coupling: [0],
        [
            new("Save()", "Method", OrderFile, 8, 17, Complexity: 3, SourceLines: 10, ExecutableLines: 4, HalsteadVolume: 0, Coupling: [0, 1]),
            new("Total", "Property", OrderFile, 20, 16, Complexity: 1, SourceLines: 1, ExecutableLines: 1, HalsteadVolume: 0, Coupling: []),
        ]),
        new("Shop.Orders", "IStore", "Interface", StoreFile, 2, 18, null, 0, 4, 0, [2],
        [
            new("Load()", "Method", StoreFile, 4, 10, 1, 1, 0, 0, [1]),
        ]),
        new("", "Program", "Class", Path.Combine(Root, "Program.cs"), 1, 7, 2, 0, 5, 0, [3], []),
    ], ["System.Collections.Generic.List<T>", "Shop.Customer", "System.IO.Stream", "System.Windows.Window"], 3, 1);

    [Theory]
    [InlineData(0, 0, 0, 100)]      // 171 × 100 / 171, an empty member
    [InlineData(0, 1, 0, 100)]      // (171 − 0.23) / 171 = 99.87
    [InlineData(4.754887502163468, 1, 1, 95)]   // a + 1: N = 3, n = 3, V = 3 log2 3; (171 − 5.2 ln V − 0.23) / 171 = 95.12
    [InlineData(0, 3, 4, 86)]       // (171 − 0.69 − 16.2 ln 4) / 171 = 86.46
    [InlineData(1000, 10, 50, 41)]  // (171 − 5.2 ln 1000 − 2.3 − 16.2 ln 50) / 171 = 40.59
    [InlineData(1_000_000, 100, 1000, 0)]   // below zero is 0
    public void TheMaintainabilityIndexIsVisualStudiosFormula(double volume, int complexity, int lines, int expected) =>
        Assert.Equal(expected, CodeMetricMath.MaintainabilityIndex(volume, complexity, lines));

    [Theory]
    [InlineData(100, CodeMetricBand.Good)]
    [InlineData(20, CodeMetricBand.Good)]
    [InlineData(19, CodeMetricBand.Moderate)]
    [InlineData(10, CodeMetricBand.Moderate)]
    [InlineData(9, CodeMetricBand.Poor)]
    [InlineData(0, CodeMetricBand.Poor)]
    public void BandsAreVisualStudios(int index, CodeMetricBand band) => Assert.Equal(band, CodeMetricMath.Band(index));

    [Fact]
    public void AveragesRoundHalfUpAndNothingIsAHundred()
    {
        Assert.Equal(98, CodeMetricMath.RoundedAverage([100, 95]));
        Assert.Equal(93, CodeMetricMath.RoundedAverage([86, 100]));
        Assert.Equal(100, CodeMetricMath.RoundedAverage([]));
    }

    [Fact]
    public void TheTreeAddsUpAsVisualStudioDoes()
    {
        var project = CodeMetricTree.Build(Shop());
        Assert.Equal(("Shop", CodeMetricLevel.Project), (project.Name, project.Level));
        Assert.Equal(["(global namespace)", "Shop.Orders"], project.Children.Select(ns => ns.Name));

        var orders = project.Children[1];
        Assert.Equal(["IStore", "Order"], orders.Children.Select(type => type.Name));
        var order = orders.Children[1];
        var save = order.Children[0];
        Assert.Equal((86, 3, (int?)null, 2, 10, 4), (save.MaintainabilityIndex, save.CyclomaticComplexity, save.DepthOfInheritance, save.ClassCoupling, save.SourceLines, save.ExecutableLines));
        Assert.Equal(100, order.Children[1].MaintainabilityIndex);
        // Complexity and executable lines: the type's own plus its members'. Coupling: List and Customer, List counted once.
        // Maintainability: the average of 86 and 100. Source lines: the declaration's own.
        Assert.Equal((93, 5, (int?)1, 2, 30, 7), (order.MaintainabilityIndex, order.CyclomaticComplexity, order.DepthOfInheritance, order.ClassCoupling, order.SourceLines, order.ExecutableLines));
        var store = orders.Children[0];
        Assert.Equal((100, 1, (int?)null, 2, 4, 0), (store.MaintainabilityIndex, store.CyclomaticComplexity, store.DepthOfInheritance, store.ClassCoupling, store.SourceLines, store.ExecutableLines));
        // The namespace: sums, the deepest type, three distinct types, and the average of 93 and 100 rounded up.
        Assert.Equal((97, 6, (int?)1, 3, 34, 7), (orders.MaintainabilityIndex, orders.CyclomaticComplexity, orders.DepthOfInheritance, orders.ClassCoupling, orders.SourceLines, orders.ExecutableLines));

        var global = project.Children[0];
        Assert.Equal((100, 0, (int?)2, 1, 5, 0), (global.MaintainabilityIndex, global.CyclomaticComplexity, global.DepthOfInheritance, global.ClassCoupling, global.SourceLines, global.ExecutableLines));
        Assert.Equal((99, 6, (int?)2, 4, 39, 7), (project.MaintainabilityIndex, project.CyclomaticComplexity, project.DepthOfInheritance, project.ClassCoupling, project.SourceLines, project.ExecutableLines));

        Assert.Same(order, save.Parent);
        Assert.Same(orders, save.Ancestor(CodeMetricLevel.Namespace));
        Assert.True(save.HasDeclaration);
        Assert.False(orders.HasDeclaration);
        Assert.Equal(9, project.DescendantsAndSelf().Count());
    }

    [Fact]
    public void AProjectWithNothingMeasuredIsAHundredAndZero()
    {
        var project = CodeMetricTree.Build(new(1, true, "Empty.csproj", "Empty", [], []));
        Assert.Equal((100, 0, (int?)null, 0, 0), (project.MaintainabilityIndex, project.CyclomaticComplexity, project.DepthOfInheritance, project.ClassCoupling, project.SourceLines));
    }

    [Fact]
    public void ThresholdsMarkComplexMembersAndHardToMaintainMembersAndTypes()
    {
        var project = CodeMetricTree.Build(Shop());
        var order = project.Children[1].Children[1];
        var save = order.Children[0];
        var thresholds = new CodeMetricThresholds(Complexity: 3, Maintainability: 90);
        Assert.True(thresholds.TooComplex(save));
        // Complexity marks members only: the type's 5 is the sum of small members.
        Assert.False(thresholds.TooComplex(order));
        Assert.True(thresholds.HardToMaintain(save));
        Assert.False(thresholds.HardToMaintain(order));
        Assert.False(thresholds.NeedsAttention(project.Children[1]));
        Assert.Equal("Complexity 3 is 3 or more, and maintainability 86 is below 90", thresholds.Reason(save));
        Assert.Null(thresholds.Reason(order));
        Assert.False(new CodeMetricThresholds().NeedsAttention(save));
        Assert.Equal(new CodeMetricThresholds(2, 1), new CodeMetricThresholds(0, -5).Clamped());
        Assert.Equal(new CodeMetricThresholds(500, 100), new CodeMetricThresholds(9999, 101).Clamped());
    }

    [Fact]
    public void HotspotsAreComplexityTimesChangesOfTheFile()
    {
        var project = CodeMetricTree.Build(Shop());
        var history = CodeMetricGitLog.Parse("\u001eaaa\u001f1700000000\0\nsrc/Order.cs\0src/IStore.cs\0\u001ebbb\u001f1700000100\0\nsrc/Order.cs\0\u001eccc\u001f1700000200\0\nsrc/Order.cs\0");
        Assert.Equal(3, history.Commits);

        var members = CodeMetricHotspots.Rank([project], CodeMetricLevel.Member, history, Root);
        Assert.Equal([("Save()", 3, 9L), ("Total", 3, 3L), ("Load()", 1, 1L)], members.Select(hotspot => (hotspot.Node.Name, hotspot.Changes, hotspot.Score)));
        Assert.Equal(1700000200, members[0].LastChanged);
        Assert.Equal("2023-11-14", members[0].LastChangedText(TimeZoneInfo.Utc));

        // Program never changed and has no complexity: it is not a hotspot.
        var types = CodeMetricHotspots.Rank([project], CodeMetricLevel.Type, history, Root);
        Assert.Equal([("Order", 15L), ("IStore", 1L)], types.Select(hotspot => (hotspot.Node.Name, hotspot.Score)));
        Assert.Single(CodeMetricHotspots.Rank([project], CodeMetricLevel.Member, history, Root, limit: 1));
    }

    [Fact]
    public void CsvQuotesWhatNeedsItAndTextIndentsByLevel()
    {
        var project = CodeMetricTree.Build(Shop() with
        {
            Types = [new("Shop", "Cart", "Class", OrderFile, 1, 1, 1, 0, 3, 0, [], [new("Add(int, string)", "Method", OrderFile, 2, 5, 1, 1, 0, 0, [])])]
        });
        var rows = project.DescendantsAndSelf().ToArray();
        var csv = CodeMetricExport.MetricsCsv(rows).Split("\r\n");
        Assert.Equal("Scope,Project,Namespace,Type,Member,Kind,Maintainability index,Cyclomatic complexity,Depth of inheritance,Class coupling,Lines of source,Lines of executable code,File,Line", csv[0]);
        Assert.Equal("Project,Shop,,,,Project,100,1,1,0,3,0,,", csv[1]);
        Assert.Equal($"Member,Shop,Shop,Cart,\"Add(int, string)\",Method,100,1,,0,1,0,{CodeMetricExport.Field(OrderFile)},2", csv[4]);
        Assert.Equal("", csv[^1]);
        Assert.Equal("\"say \"\"hi\"\"\"", CodeMetricExport.Field("say \"hi\""));

        var text = CodeMetricExport.MetricsText(rows).Split(Environment.NewLine);
        Assert.Equal("Name\tKind\tMaintainability index\tCyclomatic complexity\tDepth of inheritance\tClass coupling\tLines of source\tLines of executable code", text[0]);
        Assert.Equal("      Add(int, string)\tMethod\t100\t1\t\t0\t1\t0", text[4]);

        var history = CodeMetricGitLog.Parse("\u001eaaa\u001f0\0\nsrc/Order.cs\0");
        var hotspots = CodeMetricHotspots.Rank([project], CodeMetricLevel.Member, history, Root);
        Assert.Equal($"\"Cart.Add(int, string)\",Method,1,1,1970-01-01,1,{CodeMetricExport.Field(OrderFile)},2", CodeMetricExport.HotspotsCsv(hotspots, TimeZoneInfo.Utc).Split("\r\n")[1]);
        Assert.StartsWith("Name\tKind\tComplexity\tChanges\tLast changed\tScore", CodeMetricExport.HotspotsText(hotspots, TimeZoneInfo.Utc), StringComparison.Ordinal);
    }
}
