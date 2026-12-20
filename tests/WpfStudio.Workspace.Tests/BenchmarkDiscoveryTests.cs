using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.Workspace.Tests;

/// <summary>Benchmarks found by their attributes in a project that references BenchmarkDotNet, with what BenchmarkDotNet reads beside them.</summary>
public sealed class BenchmarkDiscoveryTests
{
    // BenchmarkDotNet's attributes as its annotations assembly declares them, enough for the semantic model.
    private const string Annotations = """
        namespace BenchmarkDotNet.Attributes
        {
            using System;
            [AttributeUsage(AttributeTargets.Method)]
            public class BenchmarkAttribute : Attribute { public bool Baseline { get; set; } public string? Description { get; set; } }
            [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
            public class ParamsAttribute : Attribute { public ParamsAttribute(params object?[] values) { } }
            public class ParamsSourceAttribute : Attribute { public ParamsSourceAttribute(string name) { } }
            public class ParamsAllValuesAttribute : Attribute { }
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public class ArgumentsAttribute : Attribute { public ArgumentsAttribute(params object?[] values) { } }
            public class ArgumentsSourceAttribute : Attribute { public ArgumentsSourceAttribute(string name) { } }
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly)]
            public class MemoryDiagnoserAttribute : Attribute { public MemoryDiagnoserAttribute(bool displayGenColumns = true) { } }
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
            public class BenchmarkCategoryAttribute : Attribute { public BenchmarkCategoryAttribute(params string[] categories) { } }
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public class GenericTypeArgumentsAttribute : Attribute { public GenericTypeArgumentsAttribute(params Type[] types) { } }
        }
        """;

    private const string Benchmarks = """
        using BenchmarkDotNet.Attributes;

        namespace Shop.Bench
        {
            [MemoryDiagnoser, BenchmarkCategory("Sorting")]
            public class SortingBenchmarks
            {
                [Params(10, 1_000)] public int Size;
                [Params("fast", "safe")] public string Mode { get; set; } = "";
                [ParamsSource(nameof(Seeds))] public int Seed;
                public static int[] Seeds => [1, 2];
                [ParamsAllValues] public bool Descending;
                public int NotAParameter;

                [Benchmark(Baseline = true, Description = "Array.Sort")] public void ArraySort() { }
                [Benchmark, BenchmarkCategory("Linq")] public int LinqOrder() => 0;
                [Benchmark, Arguments(1, 2), Arguments(3, 4)] public int Add(int left, int right) => left + right;
                [Benchmark, ArgumentsSource(nameof(Inputs))] public int Parse(string text) => text.Length;
                public static string[] Inputs => ["1"];
                public void Helper() { }
            }

            public class Outer
            {
                public class Inner { [Benchmark] public void Nested() { } }
            }

            [GenericTypeArguments(typeof(int))]
            public class Cache<T> { [Benchmark] public void Get() { } }

            public class Unbound<T> { [Benchmark] public void Get() { } }

            public sealed class Locked { [Benchmark] public void Spin() { } }

            internal class Hidden { [Benchmark] public void Look() { } }

            [MemoryDiagnoser]
            public abstract class BaseBenchmarks { [Benchmark] public void Shared() { } }

            public class Derived : BaseBenchmarks { [Benchmark] public void Own() { } }

            public class NoBenchmarks { public void Work() { } }
        }
        """;

    private const string PartOne = """
        namespace Shop.Bench { public partial class Split { [BenchmarkDotNet.Attributes.Benchmark] public void One() { } } }
        """;

    private const string PartTwo = """
        namespace Shop.Bench { public partial class Split : object { [BenchmarkDotNet.Attributes.Benchmark] public void Two() { } } }
        """;

    private const string ProjectPath = "/src/Shop.Bench/Shop.Bench.csproj";

    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly Lazy<MetadataReference> AnnotationsReference = new(() =>
    {
        var compilation = CSharpCompilation.Create("BenchmarkDotNet.Annotations", [CSharpSyntaxTree.ParseText(Annotations)], PlatformReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray(), filePath: Path.Combine(Path.GetTempPath(), "WpfStudio.Fixture", "BenchmarkDotNet.Annotations.dll"));
    });

    private static Project ProjectOf(bool withBenchmarkDotNet, params string[] sources)
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "Shop.Bench", "Shop.Bench", LanguageNames.CSharp, filePath: ProjectPath,
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            metadataReferences: withBenchmarkDotNet ? [.. PlatformReferences, AnnotationsReference.Value] : PlatformReferences));
        for (var i = 0; i < sources.Length; i++)
        {
            var path = $"/src/Shop.Bench/Source{i}.cs";
            workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project.Id), Path.GetFileName(path),
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(sources[i]), VersionStamp.Create(), path)), filePath: path));
        }
        return workspace.CurrentSolution.GetProject(project.Id)!;
    }

    private static async Task<IReadOnlyList<BenchmarkClassEntry>> FindAsync(params string[] sources)
    {
        var project = ProjectOf(true, sources);
        var compilation = (await project.GetCompilationAsync())!;
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return await BenchmarkDiscovery.FindAsync(project, CancellationToken.None);
    }

    [Fact]
    public void AProjectHasBenchmarkDotNetWhenItsReferencesHoldIt()
    {
        Assert.True(BenchmarkDiscovery.HasBenchmarkDotNet(ProjectOf(true, Benchmarks)));
        Assert.False(BenchmarkDiscovery.HasBenchmarkDotNet(ProjectOf(false, "class Plain { }")));
    }

    [Fact]
    public async Task ClassesWithBenchmarkMethodsAreFoundWithTheirParametersBaselineAndMemoryDiagnoser()
    {
        var found = await FindAsync(Benchmarks);
        var sorting = Assert.Single(found, entry => entry.ClassName == "Shop.Bench.SortingBenchmarks");
        Assert.Equal(ProjectPath, sorting.ProjectPath);
        Assert.Equal("Shop.Bench.SortingBenchmarks", sorting.TypeFilter);
        Assert.True(sorting.MemoryDiagnoser);
        Assert.Equal(["Sorting"], sorting.Categories!);
        Assert.Null(sorting.Problem);
        Assert.Equal(6, sorting.Line);
        Assert.Equal(["ArraySort", "LinqOrder", "Add", "Parse"], sorting.Methods.Select(method => method.Name));

        var parameters = sorting.Parameters!;
        Assert.Equal(["Size", "Mode", "Seed", "Descending"], parameters.Select(parameter => parameter.Name));
        Assert.Equal(["10", "1_000"], parameters[0].Values);
        Assert.Equal(["\"fast\"", "\"safe\""], parameters[1].Values);
        Assert.Equal("Seeds", parameters[2].Source);
        Assert.Empty(parameters[2].Values);
        Assert.Equal("all values", parameters[3].Source);

        var baseline = sorting.Methods[0];
        Assert.True(baseline.IsBaseline);
        Assert.Equal("Array.Sort", baseline.Description);
        Assert.Equal(15, baseline.Line);
        Assert.False(sorting.Methods[1].IsBaseline);
        Assert.Equal(["Linq"], sorting.Methods[1].Categories!);
        Assert.Equal(2, sorting.Methods[2].ArgumentSets);
        Assert.Equal(["left", "right"], sorting.Methods[2].Arguments!);
        Assert.Equal("Inputs", sorting.Methods[3].ArgumentsSource);
        Assert.Equal(["text"], sorting.Methods[3].Arguments!);

        Assert.DoesNotContain(found, entry => entry.ClassName is "Shop.Bench.NoBenchmarks" or "Shop.Bench.BaseBenchmarks");
    }

    [Fact]
    public async Task NestedAndGenericClassesGetTheFilterBenchmarkDotNetMatches()
    {
        var found = await FindAsync(Benchmarks);
        var nested = Assert.Single(found, entry => entry.ClassName == "Shop.Bench.Outer+Inner");
        Assert.Equal("Shop.Bench.Outer.Inner", nested.TypeFilter);
        var generic = Assert.Single(found, entry => entry.ClassName == "Shop.Bench.Cache`1");
        Assert.Equal("Shop.Bench.Cache<*>", generic.TypeFilter);
        Assert.Null(generic.Problem);
    }

    [Fact]
    public async Task ClassesBenchmarkDotNetWouldRefuseSayWhy()
    {
        var found = await FindAsync(Benchmarks);
        Assert.Contains("GenericTypeArguments", Assert.Single(found, entry => entry.ClassName == "Shop.Bench.Unbound`1").Problem);
        Assert.Contains("sealed", Assert.Single(found, entry => entry.ClassName == "Shop.Bench.Locked").Problem);
        Assert.Contains("public", Assert.Single(found, entry => entry.ClassName == "Shop.Bench.Hidden").Problem);
    }

    [Fact]
    public async Task AClassRunsTheBenchmarksItInheritsAndTheirMemoryDiagnoser()
    {
        var derived = Assert.Single(await FindAsync(Benchmarks), entry => entry.ClassName == "Shop.Bench.Derived");
        Assert.Equal(["Own", "Shared"], derived.Methods.Select(method => method.Name));
        Assert.True(derived.MemoryDiagnoser);
    }

    [Fact]
    public async Task ThePartsOfAPartialClassAreOneEntry()
    {
        var split = Assert.Single(await FindAsync(PartOne, PartTwo));
        Assert.Equal("Shop.Bench.Split", split.ClassName);
        Assert.Equal(["One", "Two"], split.Methods.Select(method => method.Name));
    }

    [Fact]
    public void AProjectFileThatNamesThePackageIsKnownBeforeItIsRestored()
    {
        var folder = Directory.CreateTempSubdirectory("WpfStudio.BenchmarkDiscovery.");
        try
        {
            var project = Path.Combine(folder.FullName, "Shop.Bench.csproj");
            new XDocument(new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
                new XElement("ItemGroup", new XElement("PackageReference", new XAttribute("Include", "BenchmarkDotNet"), new XAttribute("Version", "0.14.0"))))).Save(project);
            Assert.True(BenchmarkDiscovery.NamesBenchmarkDotNet(project));
            File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Assert.False(BenchmarkDiscovery.NamesBenchmarkDotNet(project));
            File.WriteAllText(project, "<Project");
            Assert.False(BenchmarkDiscovery.NamesBenchmarkDotNet(project));
            Assert.False(BenchmarkDiscovery.NamesBenchmarkDotNet(Path.Combine(folder.FullName, "Missing.csproj")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
