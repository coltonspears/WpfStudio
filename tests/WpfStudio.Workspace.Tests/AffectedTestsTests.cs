using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which tests a change can affect, in solutions of several projects held in memory.</summary>
public sealed class AffectedTestsTests
{
    private const string Framework = """
        namespace Xunit
        {
            public sealed class FactAttribute : System.Attribute { }
        }
        """;

    private const string Money = "namespace Shop.Core;\npublic record Money(decimal Amount);\n";

    private const string Cart = """
        using Shop.Core;
        namespace Shop;
        public class Cart { public Money Total { get; } = new(0); public void Add(string item) { } public static string Describe() => ""; }
        public static class CartExtensions { public static string Fill(this string item) => item; }
        """;

    private const string Price = "namespace Shop;\npublic class Price { public decimal Value { get; set; } }\n";
    private const string Unused = "namespace Other;\npublic class Unused { }\n";

    private const string CartTests = """
        using Xunit;
        namespace Shop.Tests;
        public class CartTests
        {
            [Fact] public void Adds() { var cart = new Cart(); cart.Add("a"); }
            [Fact] public void Counts() { var total = 1 + 1; }
        }
        """;

    private const string PriceTests = """
        using Xunit;
        namespace Shop.Tests;
        public class PriceTests
        {
            private readonly Price _price = new();
            [Fact] public void Rounds() { }
            [Fact] public void Compares() { }
        }
        """;

    private const string HelperTests = """
        using Xunit;
        namespace Shop.Tests;
        internal static class Builders { public static object Make() => new Cart(); }
        public class HelperTests
        {
            [Fact] public void Builds() => Builders.Make();
            [Fact] public void Plain() { }
        }
        public class ExtensionTests
        {
            [Fact] public void Fills(object o) { if (o is Shop.Cart c) { } }
            [Fact] public void Other() { }
        }
        """;

    private const string FillTests = """
        using Xunit;
        namespace Shop.Tests;
        public class FillTests
        {
            [Fact] public void FillsThroughTheExtension() => "x".Fill();
            [Fact] public void Nothing() { }
        }
        """;

    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    /// <summary>Core ← Shop ← Shop.Tests, and Other which nothing references.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly AdhocWorkspace _workspace = new();
        private readonly Dictionary<string, ProjectId> _projects = [];
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio.Affected", Guid.NewGuid().ToString("N"));

        public Fixture()
        {
            Add("Core", [], ("Money.cs", Money));
            Add("Shop", ["Core"], ("Cart.cs", Cart), ("Price.cs", Price));
            Add("Other", [], ("Unused.cs", Unused), ("View.xaml.cs", "namespace Other;\npublic partial class View { }\n"));
            Add("Shop.Tests", ["Shop"], ("Framework.cs", Framework), ("CartTests.cs", CartTests), ("PriceTests.cs", PriceTests), ("HelperTests.cs", HelperTests), ("FillTests.cs", FillTests));
        }

        public Solution Solution => _workspace.CurrentSolution;
        /// <summary>A name with a slash is a project in a folder below another's.</summary>
        public string ProjectFile(string name) => Path.Combine(Root, name, Path.GetFileName(name) + ".csproj");
        public string File(string project, string name) => Path.Combine(Root, project, name);

        public void Add(string name, string[] references, params (string Name, string Text)[] sources)
        {
            var id = ProjectId.CreateNewId(name);
            _projects[name] = id;
            var documents = sources.Select(source => DocumentInfo.Create(DocumentId.CreateNewId(id), source.Name, filePath: File(name, source.Name),
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source.Text), VersionStamp.Create(), File(name, source.Name))))).ToArray();
            _workspace.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), Path.GetFileName(name), Path.GetFileName(name), LanguageNames.CSharp, filePath: ProjectFile(name),
                compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview), documents: documents, metadataReferences: PlatformReferences,
                projectReferences: references.Select(reference => new ProjectReference(_projects[reference]))));
        }

        /// <summary>The tests as the language worker lists them.</summary>
        public async Task<IReadOnlyList<TestMethodEntry>> TestsAsync()
        {
            var tests = new List<TestMethodEntry>();
            foreach (var project in Solution.Projects)
            foreach (var document in project.Documents)
            {
                var model = (await document.GetSemanticModelAsync())!;
                foreach (var declaration in (await document.GetSyntaxRootAsync())!.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    var type = model.GetDeclaredSymbol(declaration)!;
                    foreach (var method in TestMethods.All(type))
                        tests.Add(new(project.FilePath!, TestMethods.FullName(type), method.Name, document.FilePath!, 1, 1, 1, 1));
                }
            }
            return tests;
        }

        /// <summary>Adds files to a project already there.</summary>
        public void AddFiles(string name, params (string Name, string Text)[] sources)
        {
            var solution = Solution;
            foreach (var source in sources)
                solution = solution.GetProject(_projects[name])!.AddDocument(source.Name, SourceText.From(source.Text), filePath: File(name, source.Name)).Project.Solution;
            Assert.True(_workspace.TryApplyChanges(solution));
        }

        public async Task<AffectedTestsResult> AffectedAsync(int budget, params string[] changed) =>
            await AffectedTests.FindAsync(Solution, await TestsAsync(), changed, budget, CancellationToken.None);

        public Task<AffectedTestsResult> AffectedAsync(params string[] changed) => AffectedAsync(AffectedTestsRequest.DefaultBudget, changed);

        public void Dispose() => _workspace.Dispose();
    }

    private static string[] Names(AffectedTestsResult result) => result.Tests.Select(test => test.ClassName["Shop.Tests.".Length..] + "." + test.Method).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task AChangedTestFileAffectsTheTestsDeclaredInIt()
    {
        using var fixture = new Fixture();
        var result = await fixture.AffectedAsync(fixture.File("Shop.Tests", "CartTests.cs"));
        Assert.Equal(["CartTests.Adds", "CartTests.Counts"], Names(result));
        Assert.Equal((1, 1, true), (result.ChangedFiles, result.Projects, result.IsNarrowed));
        Assert.Null(result.Status);
    }

    [Fact]
    public async Task AChangeInAReferencedProjectAffectsOnlyTheTestsThatUseWhatChanged()
    {
        using var fixture = new Fixture();
        // Adds uses Cart itself, Builds through a helper, Fills in a pattern, and FillsThroughTheExtension calls an extension method the changed file declares.
        Assert.Equal(["CartTests.Adds", "ExtensionTests.Fills", "FillTests.FillsThroughTheExtension", "HelperTests.Builds"], Names(await fixture.AffectedAsync(fixture.File("Shop", "Cart.cs"))));
        // A field of the class affects each of its tests.
        Assert.Equal(["PriceTests.Compares", "PriceTests.Rounds"], Names(await fixture.AffectedAsync(fixture.File("Shop", "Price.cs"))));
    }

    [Fact]
    public async Task AChangeInAProjectNoTestReferencesAffectsNothing()
    {
        using var fixture = new Fixture();
        var result = await fixture.AffectedAsync(fixture.File("Other", "Unused.cs"), fixture.File("Other", "View.xaml"));
        Assert.Empty(result.Tests);
        Assert.Equal((2, 0), (result.ChangedFiles, result.Projects));
        // Nor does a file outside every project, or what a build writes.
        var outside = await fixture.AffectedAsync(Path.Combine(fixture.Root, "README.txt"), fixture.File("Shop", "obj/Debug/Shop.AssemblyInfo.cs"));
        Assert.Empty(outside.Tests);
        Assert.Equal(2, outside.Ignored.Count);
    }

    [Fact]
    public async Task AChangeReachesTestsThroughAProjectTheyReferenceOnlyIndirectly()
    {
        using var fixture = new Fixture();
        // Money is in Core, which Shop.Tests reaches through Shop; Cart uses Money, and the tests that use Cart are affected.
        Assert.Equal(["CartTests.Adds", "ExtensionTests.Fills", "HelperTests.Builds"], Names(await fixture.AffectedAsync(fixture.File("Core", "Money.cs"))));
    }

    [Fact]
    public async Task PastTheBudgetEveryTestOfTheDependentProjectsIsAffected()
    {
        using var fixture = new Fixture();
        var all = (await fixture.TestsAsync()).Count;
        var result = await fixture.AffectedAsync(1, fixture.File("Shop", "Price.cs"));
        Assert.Equal(all, result.Tests.Count);
        Assert.False(result.IsNarrowed);
        Assert.Contains("every test of the 1 test project", result.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletedFileIsAChangeToItsProject()
    {
        using var fixture = new Fixture();
        var all = (await fixture.TestsAsync()).Count;
        var result = await fixture.AffectedAsync(fixture.File("Shop", "Gone.cs"));
        Assert.Equal((all, 1, true), (result.Tests.Count, result.ChangedFiles, result.IsNarrowed));
    }

    [Fact]
    public async Task XamlResourcesAndProjectFilesAreChangesToTheirProject()
    {
        using var fixture = new Fixture();
        var all = (await fixture.TestsAsync()).Count;
        Assert.Equal(all, (await fixture.AffectedAsync(fixture.File("Shop", "Themes/Generic.xaml"))).Tests.Count);
        Assert.Equal(all, (await fixture.AffectedAsync(fixture.File("Core", "Strings.resx"))).Tests.Count);
        Assert.Equal(all, (await fixture.AffectedAsync(fixture.ProjectFile("Core"))).Tests.Count);
        // A build file above the projects counts for each of them.
        Assert.Equal(all, (await fixture.AffectedAsync(Path.Combine(fixture.Root, "Directory.Build.props"))).Tests.Count);
    }

    [Fact]
    public async Task SourceThatDeclaresNoTypeIsAChangeToItsProject()
    {
        using var fixture = new Fixture();
        var solution = fixture.Solution;
        var shop = solution.Projects.Single(project => project.Name == "Shop");
        var usings = shop.AddDocument("Usings.cs", SourceText.From("global using System.Linq;\n"), filePath: fixture.File("Shop", "Usings.cs"));
        Assert.True(solution.Workspace.TryApplyChanges(usings.Project.Solution));
        Assert.Equal((await fixture.TestsAsync()).Count, (await fixture.AffectedAsync(fixture.File("Shop", "Usings.cs"))).Tests.Count);
    }

    [Fact]
    public async Task UsesThroughAliasesAndUsingStaticCount()
    {
        using var fixture = new Fixture();
        fixture.AddFiles("Shop.Tests",
            ("GlobalAliases.cs", "global using GlobalCart = Shop.Cart;\nglobal using Carts = System.Collections.Generic.List<Shop.Cart>;\n"),
            ("AliasTests.cs", """
                using Xunit;
                using Sut = Shop.Cart;
                namespace Shop.Tests;
                public class AliasTests
                {
                    [Fact] public void Local() => System.GC.KeepAlive(new Sut());
                    [Fact] public void Global() => System.GC.KeepAlive(new GlobalCart());
                    [Fact] public void Generic() => System.GC.KeepAlive(new Carts());
                    [Fact] public void Untouched() { }
                }
                """),
            ("StaticTests.cs", """
                using Xunit;
                using static Shop.Cart;
                namespace Shop.Tests;
                public class StaticTests
                {
                    [Fact] public void Describes() => System.GC.KeepAlive(Describe());
                    [Fact] public void Untouched() { }
                }
                """));
        Assert.Equal(["AliasTests.Generic", "AliasTests.Global", "AliasTests.Local", "CartTests.Adds", "ExtensionTests.Fills", "FillTests.FillsThroughTheExtension", "HelperTests.Builds", "StaticTests.Describes"],
            Names(await fixture.AffectedAsync(fixture.File("Shop", "Cart.cs"))));
        // Reached through Cart, which uses Money: the alias follows what its target reaches.
        Assert.Contains("AliasTests.Local", Names(await fixture.AffectedAsync(fixture.File("Core", "Money.cs"))));
    }

    [Fact]
    public async Task ABuildFileBesideAProjectCountsForTheProjectsBelowIt()
    {
        using var fixture = new Fixture();
        // Other/Nested.Tests is below Other's folder and references nothing.
        fixture.Add("Other/Nested.Tests", [], ("Framework.cs", Framework), ("NestedTests.cs", "using Xunit;\nnamespace Nested;\npublic class NestedTests { [Fact] public void Runs() { } }\n"));
        foreach (var file in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "Common.targets" })
            Assert.Equal(["Nested.NestedTests.Runs"], (await fixture.AffectedAsync(fixture.File("Other", file))).Tests.Select(test => test.ClassName + "." + test.Method));
        // A build file in the nested project's own folder, or below it, is its own; what a build writes is not a change.
        Assert.Single((await fixture.AffectedAsync(fixture.File("Other/Nested.Tests", "build/Local.props"))).Tests);
        Assert.Empty((await fixture.AffectedAsync(fixture.File("Other", "obj/Other.csproj.nuget.g.props"))).Tests);
    }
}
