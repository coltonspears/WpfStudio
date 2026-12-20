using System.Text;
using System.Xml;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

public sealed class TestRunReadingTests
{
    private static IReadOnlyList<TestResult> Read(string definitions, string results) => TrxReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        $"<?xml version=\"1.0\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>{results}</Results><TestDefinitions>{definitions}</TestDefinitions></TestRun>")));

    private static string Definition(string id, string className, string method) => $"<UnitTest id=\"{id}\" name=\"x\"><TestMethod className=\"{className}\" name=\"{method}\" /></UnitTest>";

    [Fact]
    public void AResultIsReadWithItsMessageItsStackTraceAndItsOutput()
    {
        var result = Assert.Single(Read(Definition("1", "Shop.Cart+Inner", "Adds"), """
            <UnitTestResult testId="1" testName="Shop.Cart+Inner.Adds" outcome="Failed" duration="00:00:01.5000000">
              <Output><StdOut>before</StdOut><ErrorInfo><Message>Expected 1 &lt; 2</Message><StackTrace>   at Shop.Cart.Inner.Adds() in C:\Shop\Cart.cs:line 7</StackTrace></ErrorInfo></Output>
            </UnitTestResult>
            """));
        Assert.Equal(new TestResult("Shop.Cart+Inner", "Adds", "", TestOutcome.Failed, TimeSpan.FromSeconds(1.5), "Expected 1 < 2", @"at Shop.Cart.Inner.Adds() in C:\Shop\Cart.cs:line 7", "before",
            "Shop.Cart+Inner.Adds"), result);
    }

    // The same method as xUnit, NUnit and MSTest write it.
    [Theory]
    [InlineData("Shop.Cart", "Many", "Shop.Cart.Many(n: 1, s: \"a(b)\")", "(n: 1, s: \"a(b)\")")]
    [InlineData("Shop.Cart", "Many(1,\"a(b)\")", "Many(1,\"a(b)\")", "(1,\"a(b)\")")]
    [InlineData("Shop.Cart, Shop.Tests, Version=1.0.0.0", "Many", "Many (1,a(b))", "(1,a(b))")]
    [InlineData("Shop.Cart(true)", "Many", "Many", "")]
    [InlineData("Shop.Cart", "Many", "a title of its own", "a title of its own")]
    [InlineData("Shop.Cart", "Shop.Cart.Many", "Shop.Cart.Many", "")]
    public void EachFrameworksWayOfNamingATestLeadsToTheSameMethod(string className, string method, string title, string expected)
    {
        static string Xml(string text) => System.Security.SecurityElement.Escape(text);
        var result = Assert.Single(Read(Definition("1", Xml(className), Xml(method)), $"<UnitTestResult testId=\"1\" testName=\"{Xml(title)}\" outcome=\"Passed\" />"));
        Assert.Equal(("Shop.Cart", "Many", expected, TestOutcome.Passed), (result.ClassName, result.Method, result.Case, result.Outcome));
    }

    [Fact]
    public void TheRowsOfADataDrivenMsTestMethodAreReadInPlaceOfTheirSummary()
    {
        var results = Read(Definition("1", "Shop.Cart", "Many"), """
            <UnitTestResult testId="1" testName="Many" outcome="Failed"><InnerResults>
              <UnitTestResult testId="1" testName="Many (1)" outcome="Passed" />
              <UnitTestResult testId="1" testName="Many (2)" outcome="Failed" />
            </InnerResults></UnitTestResult>
            """);
        Assert.Equal([("(1)", TestOutcome.Passed), ("(2)", TestOutcome.Failed)], results.Select(result => (result.Case, result.Outcome)));
    }

    [Theory]
    [InlineData("outcome=\"NotExecuted\"", TestOutcome.Skipped)]
    [InlineData("outcome=\"Inconclusive\"", TestOutcome.Skipped)]
    [InlineData("outcome=\"Timeout\"", TestOutcome.Failed)]
    [InlineData("", TestOutcome.Failed)]
    public void AnOutcomeThatIsNeitherPassedNorFailedIsSortedIn(string attribute, TestOutcome expected) =>
        Assert.Equal(expected, Assert.Single(Read(Definition("1", "Shop.Cart", "Adds"), $"<UnitTestResult testId=\"1\" testName=\"Adds\" {attribute} />")).Outcome);

    [Fact]
    public void AResultWithoutADefinitionGoesByItsTitle()
    {
        var result = Assert.Single(Read("", "<UnitTestResult testId=\"9\" testName=\"Shop.Cart.Many(text: &quot;a.b&quot;)\" outcome=\"Passed\" />"));
        Assert.Equal(("Shop.Cart", "Many", "(text: \"a.b\")"), (result.ClassName, result.Method, result.Case));
    }

    [Fact]
    public void AFileThatEndsTooSoonIsNotXml() => Assert.Throws<XmlException>(() => TrxReader.Read(new MemoryStream("<TestRun><Results>"u8.ToArray())));

    [Fact]
    public void OutputWithACharacterXmlForbidsIsStillRead() =>
        Assert.Equal("a\u0001b", Assert.Single(Read(Definition("1", "Shop.Cart", "Adds"), "<UnitTestResult testId=\"1\" testName=\"Adds\" outcome=\"Passed\"><Output><StdOut>a&#x1;b</StdOut></Output></UnitTestResult>")).Output);

    [Fact]
    public void AFilterNamesEachTestAndEscapesWhatTheFilterLanguageUses()
    {
        Assert.Null(TestFilter.ForMethods([]));
        Assert.Equal(@"FullyQualifiedName=Shop.Cart.Adds|FullyQualifiedName~Shop.Cart.Adds\(|(FullyQualifiedName~Shop.Cart\(&(FullyQualifiedName~\).Adds))", TestFilter.ForMethods([new("Shop.Cart", "Adds"), new("Shop.Cart", "Adds")]));
        Assert.EndsWith(@"|(FullyQualifiedName~Shop.Cart\(&(FullyQualifiedName~\).Adds|FullyQualifiedName~\).Removes))", TestFilter.ForMethods([new("Shop.Cart", "Adds"), new("Shop.Cart", "Removes")]), StringComparison.Ordinal);
        Assert.StartsWith(@"FullyQualifiedName=Shop.Cart.A\|B|", TestFilter.ForMethods([new("Shop.Cart", "A|B")]), StringComparison.Ordinal);
    }

    [Fact]
    public void AFilterTooLongForACommandLineNamesClassesAndThenNothing()
    {
        var oneClass = Enumerable.Range(0, 2000).Select(i => new TestName("Shop.Cart", "Test" + i));
        Assert.Equal(@"FullyQualifiedName~Shop.Cart.|FullyQualifiedName~Shop.Cart\(", TestFilter.ForMethods(oneClass));
        var manyClasses = Enumerable.Range(0, 2000).Select(i => new TestName("Shop.Cart" + i, "Test"));
        Assert.Null(TestFilter.ForMethods(manyClasses));
    }

    [Theory]
    [InlineData("  Passed Shop.Cart.Adds [68 ms]", "Shop.Cart.Adds", TestOutcome.Passed, 68)]
    [InlineData("  Passed Shop.Cart.Many(n: 1, s: \"a [b]\") [1 m 2 s]", "Shop.Cart.Many(n: 1, s: \"a [b]\")", TestOutcome.Passed, 62_000)]
    [InlineData("  Failed Shop.Cart.Adds [< 1 ms]", "Shop.Cart.Adds", TestOutcome.Failed, 1)]
    [InlineData("  Skipped Shop.Cart.Adds", "Shop.Cart.Adds", TestOutcome.Skipped, 0)]
    public void ALineThatReportsATestIsRead(string line, string title, TestOutcome outcome, int milliseconds) =>
        Assert.Equal(new FinishedTest(title, outcome, TimeSpan.FromMilliseconds(milliseconds)), TestOutputLine.ParseResult(line));

    [Theory]
    [InlineData("Passed!  - Failed:     0, Passed:     3")]
    [InlineData("     Passed: 3")]
    [InlineData("  Error Message:")]
    [InlineData("")]
    public void AnyOtherLineReportsNoTest(string line) => Assert.Null(TestOutputLine.ParseResult(line));

    [Fact]
    public void TheHostThatWaitsForADebuggerIsRead()
    {
        Assert.Equal(new WaitingTestHost(14872, "testhost"), TestOutputLine.ParseWaitingHost("Process Id: 14872, Name: testhost"));
        Assert.True(TestOutputLine.ParseWaitingHost("Process Id: 5, Name: testhost.net48.x86")!.IsNetFramework);
        Assert.Null(TestOutputLine.ParseWaitingHost("Host debugging is enabled."));
    }

    [Fact]
    public void TheSameTestInTwoFrameworksIsOneAndTwoCasesWithOneTitleAreTwo()
    {
        static TestResult Case(string title, TestOutcome outcome) => new("Shop.Cart", "Many", title, outcome, TimeSpan.Zero);
        TestResult[] older = [Case("(1)", TestOutcome.Passed), Case("(\"aaa···\")", TestOutcome.Passed), Case("(\"aaa···\")", TestOutcome.Failed)];
        TestResult[] newer = [Case("(1)", TestOutcome.Failed), Case("(\"aaa···\")", TestOutcome.Passed), Case("(\"aaa···\")", TestOutcome.Passed)];
        Assert.Equal([("(1)", TestOutcome.Failed), ("(\"aaa···\")", TestOutcome.Passed), ("(\"aaa···\")", TestOutcome.Failed)],
            BuildService.Merge([older, newer]).Select(result => (result.Case, result.Outcome)));
    }

    [Fact]
    public void ARunTakesWhatIsBuiltAndOneProjectAtATime()
    {
        var arguments = BuildService.CreateTestArguments(new(@"C:\My shop\Tests.csproj", "Release", "FullyQualifiedName=A.B"), @"C:\out").ToArray();
        Assert.Equal(["test", @"C:\My shop\Tests.csproj", "--no-build"], arguments[..3]);
        Assert.Equal(["--filter", "FullyQualifiedName=A.B"], arguments[^2..]);
        Assert.Contains("-m:1", arguments);
        Assert.Contains("Release", arguments);
        Assert.DoesNotContain("--filter", BuildService.CreateTestArguments(new("Tests.csproj"), "out"));
    }
}
