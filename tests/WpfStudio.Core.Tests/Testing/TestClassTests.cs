using WpfStudio.Contracts;
using WpfStudio.Core.Testing;
using WpfStudio.Core.UiTestRecord;

namespace WpfStudio.Core.Tests.Testing;

public sealed class TestClassTests
{
    [Theory]
    [InlineData("PricesTests", true)]
    [InlineData("PricesTest", true)]
    [InlineData("Prices_Tests", true)]
    [InlineData("PricesSpecs", true)]
    [InlineData("Prices", false)]
    [InlineData("Tests", false)]
    [InlineData("Contest", false)]
    public void AClassIsKnownForATestByItsName(string name, bool isTest) => Assert.Equal(isTest, TestClassNames.IsTestClass(name));

    [Fact]
    public void TheTypeWithMostOfTheWordsIsTheLikeliest()
    {
        Assert.Equal(["PricesRounding", "Prices"], TestClassNames.Tested("PricesRoundingTests"));
        Assert.Equal(["XamlIOReader", "XamlIO", "Xaml"], TestClassNames.Tested("XamlIOReaderTest"));
        Assert.Empty(TestClassNames.Tested("Prices"));
    }

    [Theory]
    [InlineData("RowTests", true)]
    [InlineData("RowHeightTests", true)]
    [InlineData("Row_Tests", true)]
    [InlineData("RowingTests", false)]
    [InlineData("ArrowTests", false)]
    [InlineData("RowHeight", false)]
    public void TheTestsOfATypeStartWithItsWholeName(string name, bool found) => Assert.Equal(found, TestClassNames.TestsOf("Row").IsMatch(name));

    [Fact]
    public void ANewTestGoesToTheProjectThatReferencesTheType()
    {
        var shop = Project("Shop");
        WorkspaceProject[] projects = [shop, Project("Other.Tests"), Project("Everything.Tests", shop), Project("Shop.Tests", shop)];
        UiTestRecordTestProject[] tests = [.. projects.Skip(1).Select(project => Tests(project))];

        Assert.Equal("Shop.Tests", TestClassScaffold.ProjectFor(shop, tests, projects)?.Name);
        Assert.Equal("Everything.Tests", TestClassScaffold.ProjectFor(shop, tests[..2], projects)?.Name);
        Assert.Null(TestClassScaffold.ProjectFor(shop, tests[..1], projects));
    }

    [Fact]
    public void ItGoesToTheSameFolderOnlyIfThatIsThere()
    {
        var subject = new TestClassScaffold.Subject("Prices", "Shop.Sales", null, @"C:\src\Shop\Sales\Prices.cs", Project("Shop"));
        var tests = Tests(Project("Shop.Tests"));

        Assert.Equal(@"C:\src\Shop.Tests\Sales\PricesTests.cs", TestClassScaffold.PathFor(subject, tests, _ => true));
        Assert.Equal(@"C:\src\Shop.Tests\PricesTests.cs", TestClassScaffold.PathFor(subject, tests, _ => false));
        // A linked file has no folder of its own in the project.
        Assert.Equal(@"C:\src\Shop.Tests\PricesTests.cs", TestClassScaffold.PathFor(subject with { Path = @"D:\shared\Prices.cs" }, tests, _ => true));
    }

    [Fact]
    public void TheNewFileHasATestNamedAfterTheMember()
    {
        var subject = new TestClassScaffold.Subject("Prices", "Shop.Sales", "Round", @"C:\src\Shop\Sales\Prices.cs", Project("Shop"));

        var text = TestClassScaffold.Write(subject, Tests(Project("Shop.Tests")), @"C:\src\Shop.Tests\Sales\PricesTests.cs", "", "\n");

        Assert.Equal("""
            using Shop.Sales;
            using Xunit;

            namespace Shop.Tests.Sales;

            public sealed class PricesTests
            {
                [Fact]
                public void Round()
                {
                    throw new System.NotImplementedException();
                }
            }

            """.ReplaceLineEndings("\n"), text);
    }

    [Fact]
    public void UsingsThatAreNotNeededAreLeftOut()
    {
        var subject = new TestClassScaffold.Subject("Prices", "Shop", null, @"C:\src\Shop\Prices.cs", Project("Shop"));

        // A namespace sees what the ones around it hold.
        var text = TestClassScaffold.Write(subject, Tests(Project("Shop.Tests")), @"C:\src\Shop.Tests\PricesTests.cs", """<Using Include="Xunit" />""", "\n");

        Assert.StartsWith("namespace Shop.Tests;", text);
        Assert.Contains("public void Test1()", text);
    }

    [Fact]
    public void OnDotNetFrameworkTheNamespaceHasBraces()
    {
        var subject = new TestClassScaffold.Subject("Prices", "Shop", null, @"C:\src\Shop\Prices.cs", Project("Shop"));
        var tests = Tests(Project("Shop.Tests"), UiTestRecordTestFramework.MSTest) with { TargetsFramework = true };

        var text = TestClassScaffold.Write(subject, tests, @"C:\src\Shop.Tests\PricesTests.cs", "global using Microsoft.VisualStudio.TestTools.UnitTesting;", "\n");

        Assert.StartsWith("namespace Shop.Tests\n{\n    [TestClass]\n    public sealed class PricesTests\n    {\n        [TestMethod]\n", text);
        Assert.EndsWith("    }\n}\n", text);
    }

    private static WorkspaceProject Project(string name, params WorkspaceProject[] references) =>
        new(name, name, $@"C:\src\{name}\{name}.csproj", "net10.0", null, false, [], name,
            Dependencies: [.. references.Select(reference => new ProjectDependency("Project", reference.Name, null, reference.ProjectPath))]);

    private static UiTestRecordTestProject Tests(WorkspaceProject project, UiTestRecordTestFramework framework = UiTestRecordTestFramework.XUnit) =>
        new(project.Name, project.ProjectPath, framework, ReferencesFlaUI: false, HasWindowsDesktop: false, project.Name);
}
