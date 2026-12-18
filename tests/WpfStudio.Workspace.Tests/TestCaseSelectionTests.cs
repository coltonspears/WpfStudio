using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>The cases of parameterized tests as each framework's results file gives them, and the filter that runs one of them.</summary>
public sealed class TestCaseSelectionTests
{
    private static IReadOnlyList<TestResult> Read(string trx) => TrxReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(trx)));

    [Theory]
    [InlineData(nameof(TestRunSetupSamples.XunitTwo), "Shop.Cart", TestFramework.XUnit, "(n: 2)", "Shop.Cart.Many(n: 2)")]
    [InlineData(nameof(TestRunSetupSamples.NUnit), "Shop.Cart", TestFramework.NUnit, "(2)", "Shop.Cart.Many(2)")]
    [InlineData(nameof(TestRunSetupSamples.MSTest), "Shop.Cart", TestFramework.MSTest, "(2)", "Many (2)")]
    [InlineData(nameof(TestRunSetupSamples.MSTestRunner), "Runner.Cart", TestFramework.MSTest, "(2)", "Many (2)")]
    [InlineData(nameof(TestRunSetupSamples.XunitThree), "Three.Cart", TestFramework.XUnit, "(n: 2)", "Three.Cart.Many(n: 2)")]
    public void EachFrameworksResultsGiveEveryCaseItsOutcomeAndTheNameThatPicksItOut(string sample, string className, TestFramework framework, string failedCase, string failedTitle)
    {
        var results = Read(Sample(sample));
        Assert.Equal(4, results.Count);
        Assert.All(results, result => Assert.Equal((className, framework), (result.ClassName, result.Framework)));
        var many = results.Where(result => result.Method == "Many").OrderBy(result => result.Case, StringComparer.Ordinal).ToArray();
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed], many.Select(result => result.Outcome));
        Assert.Equal((failedCase, failedTitle), (many[1].Case, many[1].Title));
        Assert.NotEmpty(many[1].Message);
        Assert.True(many[1].Duration > TimeSpan.Zero);
        Assert.Equal(2, results.Count(result => result.Method == "Odd"));
    }

    private static string Sample(string name) => name switch
    {
        nameof(TestRunSetupSamples.XunitTwo) => TestRunSetupSamples.XunitTwo,
        nameof(TestRunSetupSamples.NUnit) => TestRunSetupSamples.NUnit,
        nameof(TestRunSetupSamples.MSTest) => TestRunSetupSamples.MSTest,
        nameof(TestRunSetupSamples.MSTestRunner) => TestRunSetupSamples.MSTestRunner,
        _ => TestRunSetupSamples.XunitThree,
    };

    [Theory]
    [InlineData(nameof(TestRunSetupSamples.XunitTwo), "FullyQualifiedName=Shop.Cart.Odd&DisplayName=Shop.Cart.Odd\\(s: \"x\\(y\\)\"\\)")]
    [InlineData(nameof(TestRunSetupSamples.NUnit), "FullyQualifiedName=Shop.Cart.Odd\\(\"x\\(y\\)\"\\)")]
    [InlineData(nameof(TestRunSetupSamples.MSTest), "FullyQualifiedName=Shop.Cart.Odd&Name=Odd \\(\"x\\(y\\)\"\\)")]
    [InlineData(nameof(TestRunSetupSamples.MSTestRunner), "FullyQualifiedName=Runner.Cart.Odd&Name=Odd \\(\"x\\(y\\)\"\\)")]
    [InlineData(nameof(TestRunSetupSamples.XunitThree), "FullyQualifiedName=Three.Cart.Odd&DisplayName=Three.Cart.Odd\\(s: \"x\\(y\\)\"\\)")]
    public void ACaseIsPickedOutTheWayItsFrameworkNamesIt(string sample, string expected)
    {
        var odd = Read(Sample(sample)).Where(result => result.Method == "Odd").ToArray();
        var filter = TestFilter.ForCase(odd.Single(result => result.Case.Contains("x(y)", StringComparison.Ordinal)), odd);
        Assert.Equal((expected, null), (filter.Filter, filter.Reason));
    }

    // Each title was printed by a real run of xUnit, and each filter ran exactly that case through dotnet test.
    [Theory]
    [InlineData("Shop.Cart.Odd(s: \"a,b\")", "Shop.Cart.Odd\\(s: \"a,b\"\\)")]
    [InlineData("Shop.Cart.Odd(s: \"x(y)\")", "Shop.Cart.Odd\\(s: \"x\\(y\\)\"\\)")]
    [InlineData("Shop.Cart.Odd(s: \"a|b&c=d!e~f\\\\g\")", "Shop.Cart.Odd\\(s: \"a\\|b\\&c\\=d\\!e\\~f\\\\\\\\g\"\\)")]
    [InlineData("Shop.Cart.Odd(s: \"semi;colon\")", "Shop.Cart.Odd\\(s: \"semi;colon\"\\)")]
    [InlineData("Shop.Cart.Odd(s: \"sp ace\")", "Shop.Cart.Odd\\(s: \"sp ace\"\\)")]
    public void TheDisplayNameOfAnXunitCaseIsEscaped(string title, string escaped)
    {
        var result = Case(title, TestFramework.XUnit);
        Assert.Equal("FullyQualifiedName=Shop.Cart.Odd&DisplayName=" + escaped, TestFilter.ForCase(result, [result]).Filter);
    }

    private static TestResult Case(string title, TestFramework? framework, string method = "Odd") => new("Shop.Cart", method, "", TestOutcome.Passed, TimeSpan.Zero, Title: title, Framework: framework);

    [Theory]
    [InlineData('\\', "\\\\")]
    [InlineData('(', "\\(")]
    [InlineData(')', "\\)")]
    [InlineData('&', "\\&")]
    [InlineData('|', "\\|")]
    [InlineData('=', "\\=")]
    [InlineData('!', "\\!")]
    [InlineData('~', "\\~")]
    [InlineData(',', ",")]
    [InlineData('"', "\"")]
    [InlineData(' ', " ")]
    [InlineData(';', ";")]
    public void EachCharacterTheFilterLanguageUsesIsEscapedAndNoOther(char character, string expected) => Assert.Equal("a" + expected + "b", TestFilter.Escape("a" + character + "b"));

    [Theory]
    [InlineData("Name=a,b", "Name=a%2Cb")]
    [InlineData("Name=a;b", "Name=a%3Bb")]
    [InlineData("Name=\"a\"", "Name=%22a%22")]
    [InlineData("Name=100%", "Name=100%25")]
    [InlineData("FullyQualifiedName~Shop.Cart\\(", "FullyQualifiedName~Shop.Cart\\(")]
    public void DotnetTestGetsCommasSemicolonsQuotesAndPercentsInMSBuildsEscapes(string filter, string expected) => Assert.Equal(expected, TestFilter.ForMSBuild(filter));

    [Fact]
    public void TwoCasesWithTheSameNameRunTheWholeTestAndSaySo()
    {
        // xUnit cuts long arguments short, so that two cases can have one display name.
        var one = Case("Shop.Cart.Odd(s: \"aaaa···\")", TestFramework.XUnit) with { Outcome = TestOutcome.Failed };
        var two = Case("Shop.Cart.Odd(s: \"aaaa···\")", TestFramework.XUnit);
        var filter = TestFilter.ForCase(one, [one, two, Case("Shop.Cart.Odd(s: \"b\")", TestFramework.XUnit)]);
        Assert.Null(filter.Filter);
        Assert.Equal("Another case of this test has the same name, so all cases of the test run", filter.Reason);
    }

    [Fact]
    public void ACaseFromResultsThatDoNotNameTheirFrameworkRunsTheWholeTest()
    {
        var result = Case("Odd (1)", null);
        Assert.Null(TestFilter.ForCase(result, [result]).Filter);
        Assert.NotNull(TestFilter.ForCase(result, [result]).Reason);
        var untitled = Case("", TestFramework.MSTest);
        Assert.Null(TestFilter.ForCase(untitled, [untitled]).Filter);
    }

    [Theory]
    [InlineData("Shop.Cart.Odd(s: \"q\\\"uote\")")]
    [InlineData("ends with a backslash\\")]
    public void ANameDotnetTestCannotPassOnUnchangedRunsTheWholeTest(string title)
    {
        var result = Case(title, TestFramework.XUnit);
        var filter = TestFilter.ForCase(result, [result]);
        Assert.Equal((null, "This case's name cannot be put in a filter, so all cases of the test run"), (filter.Filter, filter.Reason));
    }

    [Theory]
    [InlineData("executor://xunit/VsTestRunner3/netcore/", TestFramework.XUnit)]
    [InlineData("executor://f323cba7-1175-4685-a724-63cf0ae3504f/xunit.v3/4.0.4", TestFramework.XUnit)]
    [InlineData("executor://nunit3testexecutor/", TestFramework.NUnit)]
    [InlineData("executor://mstestadapter/v4", TestFramework.MSTest)]
    [InlineData("executor://MSTestExtension/4.5.3", TestFramework.MSTest)]
    [InlineData("executor://other/", null)]
    [InlineData(null, null)]
    public void TheFrameworkIsKnownByItsAdapter(string? adapter, TestFramework? expected) => Assert.Equal(expected, TrxReader.FrameworkOf(adapter));

    [Fact]
    public void AnNUnitCaseOfAFixtureWithArgumentsIsNamedWithThem()
    {
        var result = Assert.Single(Read("""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results><UnitTestResult testId="1" testName="Many(1)" outcome="Passed" /></Results>
              <TestDefinitions><UnitTest id="1"><TestMethod adapterTypeName="executor://nunit3testexecutor/" className="Shop.Cart(true)" name="Many(1)" /></UnitTest></TestDefinitions>
            </TestRun>
            """));
        Assert.Equal(("Shop.Cart", "Many", "(1)", "Shop.Cart(true).Many(1)"), (result.ClassName, result.Method, result.Case, result.Title));
        Assert.Equal("FullyQualifiedName=Shop.Cart\\(true\\).Many\\(1\\)", TestFilter.ForCase(result, [result]).Filter);
    }

    [Fact]
    public void AMicrosoftTestingPlatformHostThatWaitsForADebuggerIsRead() =>
        Assert.Equal(new WaitingTestHost(2567, "dotnet"), TestOutputLine.ParseWaitingHost("Waiting for debugger to attach... Process Id: 2567, Name: dotnet"));
}
