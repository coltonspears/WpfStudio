using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>Filters, baselines and the benchmark at a line, read from a catalog.</summary>
public sealed class BenchmarkCatalogQueryTests
{
    private static readonly string File = Path.Combine(Path.GetTempPath(), "Shop.Bench", "Sorting.cs");
    private const string Project = "/src/Shop.Bench/Shop.Bench.csproj";

    private static BenchmarkMethodEntry Method(string name, int start, int end, bool baseline = false) => new(name, File, start, 9, start, end, baseline);

    private static readonly BenchmarkClassEntry Outer = new(Project, "Shop.Bench.Outer", "Shop.Bench.Outer", File, 3, 14, 3, 30,
        [Method("Plain", 5, 6, baseline: true), Method("Fancy", 8, 9)]);

    private static readonly BenchmarkClassEntry Inner = new(Project, "Shop.Bench.Outer+Inner", "Shop.Bench.Outer.Inner", File, 12, 18, 12, 20, [Method("Deep", 14, 15)]);
    private static readonly BenchmarkClassEntry Cache = new(Project, "Shop.Bench.Cache`1", "Shop.Bench.Cache<*>", File, 32, 14, 32, 40, [Method("Get", 34, 35)]);

    private static readonly BenchmarkClassEntry Other = new("/src/Other/Other.csproj", "Other.Bench", "Other.Bench", "/src/Other/Bench.cs", 1, 1, 1, 9,
        [new("Run", "/src/Other/Bench.cs", 3, 1, 3, 4, IsBaseline: true)]);

    private static readonly BenchmarkCatalog Catalog = new([new(Project, "Shop.Bench"), new("/src/Other/Other.csproj", "Other")], [Outer, Inner, Cache, Other]);

    [Fact]
    public void AClassThatNestsAnotherIsRunMethodByMethod()
    {
        Assert.Equal(["Shop.Bench.Outer.Plain", "Shop.Bench.Outer.Fancy"], BenchmarkCatalogQuery.ClassFilters(Catalog, Outer));
        Assert.Equal(["Shop.Bench.Outer.Inner.*"], BenchmarkCatalogQuery.ClassFilters(Catalog, Inner));
        Assert.Equal(["Shop.Bench.Cache<*>.*"], BenchmarkCatalogQuery.ClassFilters(Catalog, Cache));
        Assert.Equal("Shop.Bench.Cache<*>.Get", BenchmarkCatalogQuery.MethodFilter(Cache, Cache.Methods[0]));
    }

    [Fact]
    public void BaselinesAreThoseOfTheProject() =>
        Assert.Equal(["Shop.Bench.Outer.Plain"], BenchmarkCatalogQuery.Baselines(Catalog, Project));

    [Fact]
    public void TheLineFindsTheMethodOrTheInnermostClass()
    {
        Assert.Equal((Outer, Outer.Methods[1]), BenchmarkCatalogQuery.At(Catalog, File, 9));
        Assert.Equal((Inner, Inner.Methods[0]), BenchmarkCatalogQuery.At(Catalog, File, 14));
        Assert.Equal((Inner, (BenchmarkMethodEntry?)null), BenchmarkCatalogQuery.At(Catalog, File, 19));
        Assert.Equal((Outer, (BenchmarkMethodEntry?)null), BenchmarkCatalogQuery.At(Catalog, File, 25));
        Assert.Null(BenchmarkCatalogQuery.At(Catalog, File, 31));
        Assert.Null(BenchmarkCatalogQuery.At(Catalog, Path.Combine(Path.GetTempPath(), "Elsewhere.cs"), 9));
    }

    [Fact]
    public void AResultIsTracedToItsMethodThroughItsFilterName()
    {
        var generic = BenchmarkComparisonTests.Result("Get", 10) with { Namespace = "Shop.Bench", Type = "Cache<Int32>" };
        Assert.Equal((Cache, Cache.Methods[0]), BenchmarkCatalogQuery.Of(Catalog, Project, generic));
        var nested = BenchmarkComparisonTests.Result("Deep", 10) with { Namespace = "Shop.Bench", Type = "Outer.Inner" };
        Assert.Equal((Inner, Inner.Methods[0]), BenchmarkCatalogQuery.Of(Catalog, Project, nested));
        Assert.Null(BenchmarkCatalogQuery.Of(Catalog, Project, BenchmarkComparisonTests.Result("Gone", 10)));
    }

    [Theory]
    [InlineData("Shop.Bench.Outer+Inner", "Shop.Bench.Outer.Inner")]
    [InlineData("Shop.Bench.Cache`1", "Shop.Bench.Cache<>")]
    [InlineData("Shop.Bench.Map`2+Entry", "Shop.Bench.Map<>.Entry")]
    public void ClassNamesAreShownAsTheyAreWritten(string className, string shown) =>
        Assert.Equal(shown, BenchmarkCatalogQuery.DisplayName(Outer with { ClassName = className }));
}
