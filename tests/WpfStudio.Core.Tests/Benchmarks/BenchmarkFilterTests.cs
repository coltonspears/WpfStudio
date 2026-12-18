using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>The --filter patterns that choose a class or a method, matched the way BenchmarkDotNet matches its globs.</summary>
public sealed class BenchmarkFilterTests
{
    [Fact]
    public void NestedTypesAreJoinedByDotsAndGenericOnesTakeAnyArguments()
    {
        Assert.Equal("Shop.Benchmarks.Outer.Inner", BenchmarkFilter.TypeFilter("Shop.Benchmarks", [("Outer", 0), ("Inner", 0)]));
        Assert.Equal("Shop.Benchmarks.Cache<*>", BenchmarkFilter.TypeFilter("Shop.Benchmarks", [("Cache", 1)]));
        Assert.Equal("Shop.Holder<*>.Inner", BenchmarkFilter.TypeFilter("Shop", [("Holder", 2), ("Inner", 0)]));
        Assert.Equal("Global", BenchmarkFilter.TypeFilter(null, [("Global", 0)]));
    }

    [Fact]
    public void AMethodPatternMatchesItsBenchmarksWithAnyParametersAndNoOtherMethod()
    {
        var generic = BenchmarkFilter.ForMethod("Shop.Benchmarks.Cache<*>", "Get");
        Assert.Equal("Shop.Benchmarks.Cache<*>.Get", generic);
        Assert.True(BenchmarkFilter.Matches(generic, "Shop.Benchmarks.Cache<Int32>.Get"));
        Assert.True(BenchmarkFilter.Matches(generic, "Shop.Benchmarks.Cache<String>.Get"));
        Assert.False(BenchmarkFilter.Matches(generic, "Shop.Benchmarks.Cache<Int32>.GetMany"));
        Assert.False(BenchmarkFilter.Matches(generic, "Shop.Benchmarks.CacheOther.Get"));
        var nested = BenchmarkFilter.ForMethod("Shop.Benchmarks.Outer.Inner", "Parse");
        Assert.True(BenchmarkFilter.Matches(nested, "Shop.Benchmarks.Outer.Inner.Parse"));
        Assert.True(BenchmarkFilter.Matches(nested, "shop.benchmarks.outer.inner.parse"));
        Assert.False(BenchmarkFilter.Matches(nested, "Shop.Benchmarks.Outer.Inner.ParseAll"));
        // The glob's other characters are taken literally.
        Assert.False(BenchmarkFilter.Matches("Shop.A.B", "ShopxAxB"));
        Assert.True(BenchmarkFilter.Matches("Shop.?.B", "Shop.A.B"));
    }

    [Fact]
    public void AClassRunsWithOneWildcardUnlessABenchmarkClassIsNestedInIt()
    {
        string[] all = ["Shop.Outer", "Shop.Outer.Inner", "Shop.OuterTwo", "Shop.Cache<*>"];
        Assert.Equal(["Shop.OuterTwo.*"], BenchmarkFilter.ForClass("Shop.OuterTwo", ["A"], all));
        Assert.Equal(["Shop.Outer.Inner.*"], BenchmarkFilter.ForClass("Shop.Outer.Inner", ["Parse"], all));
        Assert.Equal(["Shop.Cache<*>.*"], BenchmarkFilter.ForClass("Shop.Cache<*>", ["Get"], all));
        // Shop.Outer.* would also run Shop.Outer.Inner's benchmarks, so its own are named one by one.
        var outer = BenchmarkFilter.ForClass("Shop.Outer", ["Sum", "Max", "Sum"], all);
        Assert.Equal(["Shop.Outer.Sum", "Shop.Outer.Max"], outer);
        Assert.False(BenchmarkFilter.MatchesAny(outer, "Shop.Outer.Inner.Parse"));
        Assert.True(BenchmarkFilter.MatchesAny(outer, "Shop.Outer.Max"));
        Assert.True(BenchmarkFilter.Matches(BenchmarkFilter.Everything, "Anything.At.All"));
    }

    [Theory]
    [InlineData(BenchmarkJob.Dry, false, "dry")]
    [InlineData(BenchmarkJob.Short, true, "short")]
    [InlineData(BenchmarkJob.Medium, true, "medium")]
    [InlineData(BenchmarkJob.Default, false, "default")]
    public void TheCommandRunsTheProjectInReleaseWithTheChosenJobAndMemory(BenchmarkJob job, bool memory, string value)
    {
        var arguments = BenchmarkCommandLine.Arguments("/src/My Bench/My.Bench.csproj", ["Shop.A.*", "Shop.B.Run"], job, memory, "/src/.wpfstudio/benchmarks/runs/20261201-090000");
        string[] expected =
        [
            "run", "-c", "Release", "--project", "/src/My Bench/My.Bench.csproj", "--", "--filter", "Shop.A.*", "Shop.B.Run", "--job", value,
            .. memory ? ["--memory"] : Array.Empty<string>(), "--exporters", "json", "--artifacts", "/src/.wpfstudio/benchmarks/runs/20261201-090000",
        ];
        Assert.Equal(expected, arguments);
        Assert.Equal(job, BenchmarkCommandLine.ParseJob(value.ToUpperInvariant()));
        Assert.StartsWith("dotnet run -c Release --project \"/src/My Bench/My.Bench.csproj\" -- --filter Shop.A.* Shop.B.Run --job " + value, BenchmarkCommandLine.Display(arguments), StringComparison.Ordinal);
    }

    [Fact]
    public void ARunNeedsAFilterAndRunsInTheSameSecondGetANumber()
    {
        Assert.Throws<ArgumentException>(() => BenchmarkCommandLine.Arguments("/p.csproj", [], BenchmarkJob.Short, true, "/a"));
        Assert.Null(BenchmarkCommandLine.ParseJob("long"));
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var first = BenchmarkCommandLine.RunId(at, _ => false);
        Assert.Matches("^[0-9]{8}-[0-9]{6}$", first);
        Assert.Equal(first + "-3", BenchmarkCommandLine.RunId(at, id => id == first || id == first + "-2"));
    }
}
