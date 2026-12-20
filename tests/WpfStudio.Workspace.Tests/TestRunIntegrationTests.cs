using System.Collections.Concurrent;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>A real xUnit project, found by the language worker and run by the SDK.</summary>
public sealed class TestRunIntegrationTests
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>
        </Project>
        """;

    private const string Source = """
        using Xunit;
        namespace Shop;
        public abstract class Base { [Fact] public void Inherited() { } }
        public class SlowFactAttribute : FactAttribute { }
        public class Cart(Xunit.Abstractions.ITestOutputHelper output) : Base
        {
            [Fact] public void Adds() => output.WriteLine("hello");
            [Fact] public void Fails() => Assert.Equal(1, 2);
            [Fact(Skip = "not now")] public void Skipped() { }
            [SlowFact] public void Derived() { }
            [Theory, InlineData(1, "a(b)"), InlineData(2, "x, y")] public void Many(int n, string s) => Assert.True(n == 1, s);
            public void Helper() { }
            public class Inner { [Fact] public void Nested() { } }
        }
        public abstract class Generic<T> { [Fact] public void Open() { } }
        public class Closed : Generic<int> { }
        """;

    [Fact]
    public async Task TheTestsFoundInTheSourceAreTheOnesARunReports()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-TestRun-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = Path.Combine(directory, "Shop.Tests.csproj");
            var source = Path.Combine(directory, "Cart.cs");
            await File.WriteAllTextAsync(project, Project);
            await File.WriteAllTextAsync(source, Source);
            var build = new BuildService();
            var built = await build.RunAsync(new(project, BuildOperation.Build));
            Assert.True(built.ExitCode == 0, string.Join('\n', built.Diagnostics.Select(diagnostic => diagnostic.Message)));

            IReadOnlyList<TestMethodEntry> tests;
            await using (var client = new WorkspaceClient())
            {
                await client.LoadAsync(new(project));
                tests = await client.GetTestsAsync();
                Assert.All(tests, test => Assert.Equal((project, source), (test.ProjectPath, test.Path)));
                var adds = tests.Single(test => test.Method == "Adds");
                Assert.Equal((7, 7, 7), (adds.Line, adds.StartLine, adds.EndLine));

                // A test in the editor counts before it is saved.
                var edited = Source.Replace("public void Helper", "[Fact] public void Helper", StringComparison.Ordinal);
                Assert.True((await client.UpdateDocumentAsync(new(source, edited, 1, Analyze: false))).Accepted);
                Assert.Contains(await client.GetTestsAsync(), test => test.Method == "Helper");
                var lenses = await client.GetCodeLensAsync(new(source, 1));
                Assert.Equal(new TestLens("Shop.Cart", "Adds"), lenses.Entries.Single(entry => entry.Name == "Adds").Test);
                Assert.Equal(new TestLens("Shop.Cart+Inner", null), lenses.Entries.Single(entry => entry.Name == "Inner").Test);
                Assert.Null(lenses.Entries.Single(entry => entry.Name == "Base").Test);
            }

            var events = new ConcurrentQueue<TestRunEvent>();
            var run = await build.RunTestsAsync(new(project), events.Enqueue);
            Assert.True(run.HasResults);
            Assert.NotEqual(0, run.ExitCode);
            Assert.Equal(tests.Select(test => (test.ClassName, test.Method)).Order(), run.Results.Select(result => (result.ClassName, result.Method)).Distinct().Order());
            Assert.Equal(("hello", TestOutcome.Passed), Single("Adds") is var passed ? (passed.Output, passed.Outcome) : default);
            Assert.Equal(TestOutcome.Skipped, Single("Skipped").Outcome);
            Assert.Contains("Assert.Equal() Failure", Single("Fails").Message, StringComparison.Ordinal);
            Assert.Contains("Cart.cs:line 8", Single("Fails").StackTrace, StringComparison.Ordinal);
            Assert.Equal([("(n: 1, s: \"a(b)\")", TestOutcome.Passed), ("(n: 2, s: \"x, y\")", TestOutcome.Failed)], run.Results.Where(result => result.Method == "Many").Select(result => (result.Case, result.Outcome)).Order());
            Assert.Equal(run.Results.Count, events.Count(step => step.Finished is not null));

            // Only the chosen ones run.
            var one = await build.RunTestsAsync(new(project, Filter: TestFilter.ForMethods([new("Shop.Cart+Inner", "Nested"), new("Shop.Cart", "Many")])));
            Assert.Equal(["Many", "Many", "Nested"], one.Results.Select(result => result.Method).Order());
            var none = await build.RunTestsAsync(new(project, Filter: "FullyQualifiedName=Shop.Cart.Gone"));
            Assert.Empty(none.Results);

            TestResult Single(string method) => run.Results.Single(result => result.Method == method);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TestsOfEveryFrameworkAndOfEveryPartOfAClassAreFoundOnce()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-TestRun-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = Path.Combine(directory, "Shop.Tests.csproj");
            await File.WriteAllTextAsync(project, Project.Replace("<TargetFramework>net10.0</TargetFramework>", "<TargetFrameworks>net10.0;net10.0-windows</TargetFrameworks>", StringComparison.Ordinal));
            await File.WriteAllTextAsync(Path.Combine(directory, "A.cs"), "namespace Shop;\npublic partial class Cart { public int Count { get; set; } }\n");
            await File.WriteAllTextAsync(Path.Combine(directory, "B.cs"), """
                using Xunit;
                namespace Shop;
                public abstract class Base { [Fact] public void Inherited() { } }
                public partial class Cart : Base { }
                public partial class Cart { [Fact, Trait("Category", "Fast")] public void Adds() { } }
                public class Desktop
                {
                #if WINDOWS
                    [Fact] public void OnlyOnWindows() { }
                #else
                    [Fact] public void Elsewhere() { }
                #endif
                }
                """);
            var restored = await new BuildService().RunAsync(new(project, BuildOperation.Restore));
            Assert.True(restored.ExitCode == 0, string.Join('\n', restored.Diagnostics.Select(diagnostic => diagnostic.Message)));
            await using var client = new WorkspaceClient();
            await client.LoadAsync(new(project));
            var tests = await client.GetTestsAsync();
            Assert.Equal(["Cart.Adds", "Cart.Inherited", "Desktop.Elsewhere", "Desktop.OnlyOnWindows"],
                tests.Select(test => test.ClassName["Shop.".Length..] + "." + test.Method).Order(StringComparer.Ordinal));
            // Traits and the tests a change affects come through the worker as well; a part of a class affects each of its tests.
            Assert.Equal([new TestTrait("Category", "Fast", TestFramework.XUnit)], tests.Single(test => test.Method == "Adds").Traits);
            var affected = await client.GetAffectedTestsAsync(new([Path.Combine(directory, "A.cs")]));
            Assert.Equal(["Adds", "Inherited"], affected.Tests.Select(test => test.Method).Order(StringComparer.Ordinal));
            Assert.Equal((1, true), (affected.ChangedFiles, affected.IsNarrowed));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
