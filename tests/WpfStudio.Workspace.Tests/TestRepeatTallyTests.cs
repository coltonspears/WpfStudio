using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>What a repeated run makes of each test's results: pass rates, the first failure, and the run it was in.</summary>
public sealed class TestRepeatTallyTests
{
    private const string Project = "/src/Shop.Tests/Shop.Tests.csproj";

    private static TestResult Result(string method, TestOutcome outcome, string @case = "", string message = "", string className = "Shop.Tests.Orders") =>
        new(className, method, @case, outcome, TimeSpan.FromMilliseconds(5), message);

    private static void Run(TestRepeatTally tally, params TestResult[] results)
    {
        tally.Add(Project, results);
        tally.EndRun(completed: true);
    }

    [Fact]
    public void ATestThatDoesNotPassEveryTimeIsListedWithItsPassRate()
    {
        var tally = new TestRepeatTally();
        for (int run = 1; run <= 10; run++)
            Run(tally, Result("SavesTwice", run is 3 or 6 or 9 ? TestOutcome.Failed : TestOutcome.Passed, message: $"Expected 2 but was 1 in run {run}"),
                Result("Totals", TestOutcome.Passed), Result("Ships", TestOutcome.Skipped));

        var line = Assert.Single(tally.NotAlwaysPassed());

        Assert.Equal(10, tally.Runs);
        Assert.Equal("Orders.SavesTwice: passed 7 of 10", line.Text);
        Assert.Equal(0.7, line.PassRate, 3);
        Assert.Equal(3, line.FirstFailedRun);
        Assert.Equal("Expected 2 but was 1 in run 3", line.FirstFailure?.Message);
        Assert.Equal("3 failed, first failed in run 3", line.Detail);
        Assert.Equal(3, tally.FirstFailedRun);
        Assert.Equal(3, tally.Lines().Count);
    }

    [Fact]
    public void TheLowestPassRateComesFirst()
    {
        var tally = new TestRepeatTally();
        for (int run = 1; run <= 4; run++)
            Run(tally, Result("Rarely", run == 1 ? TestOutcome.Passed : TestOutcome.Failed), Result("Mostly", run == 2 ? TestOutcome.Failed : TestOutcome.Passed),
                Result("Never", TestOutcome.Failed));

        Assert.Equal(["Orders.Never: passed 0 of 4", "Orders.Rarely: passed 1 of 4", "Orders.Mostly: passed 3 of 4"], tally.NotAlwaysPassed().Select(line => line.Text));
    }

    [Fact]
    public void ARunStoppedPartWayIsNotCounted()
    {
        var tally = new TestRepeatTally();
        Run(tally, Result("Saves", TestOutcome.Passed));
        tally.Add(Project, [Result("Saves", TestOutcome.Failed)]);

        Assert.False(tally.EndRun(completed: false));

        Assert.Equal(1, tally.Runs);
        Assert.Equal(0, tally.FirstFailedRun);
        Assert.Empty(tally.NotAlwaysPassed());
    }

    [Fact]
    public void EndingARunSaysWhetherATestFailedInIt()
    {
        var tally = new TestRepeatTally();
        tally.Add(Project, [Result("Saves", TestOutcome.Passed)]);
        Assert.False(tally.EndRun(completed: true));
        tally.Add(Project, [Result("Saves", TestOutcome.Failed, message: "Boom")]);
        Assert.True(tally.EndRun(completed: true));

        Assert.Equal(2, tally.FirstFailedRun);
    }

    [Fact]
    public void ATestRunForTwoFrameworksCountsItsWorstResultOncePerRun()
    {
        var tally = new TestRepeatTally();
        Run(tally, Result("Saves", TestOutcome.Failed, message: "On .NET Framework"), Result("Saves", TestOutcome.Passed));
        Run(tally, Result("Saves", TestOutcome.Passed), Result("Saves", TestOutcome.Passed));

        var line = Assert.Single(tally.NotAlwaysPassed());
        Assert.Equal((2, 1, 1), (line.Runs, line.Passed, line.Failed));
        Assert.Equal("On .NET Framework", line.FirstFailure?.Message);
    }

    [Fact]
    public void ATestWithoutAResultInSomeRunsIsListedWithThem()
    {
        var tally = new TestRepeatTally();
        Run(tally, Result("Saves", TestOutcome.Passed), Result("Other", TestOutcome.Passed));
        Run(tally, Result("Other", TestOutcome.Passed));

        var line = Assert.Single(tally.NotAlwaysPassed());
        Assert.Equal("Orders.Saves: passed 1 of 2", line.Text);
        Assert.Equal(1, line.Missing);
        Assert.Equal("1 without a result", line.Detail);
    }

    [Fact]
    public void ATestSkippedEveryTimeIsNotFlaky()
    {
        var tally = new TestRepeatTally();
        Run(tally, Result("Ships", TestOutcome.Skipped));
        Run(tally, Result("Ships", TestOutcome.Skipped));

        Assert.Empty(tally.NotAlwaysPassed());
    }

    [Theory]
    [InlineData("Shop.Tests.Orders", "Many", "(count: 1)", "Orders.Many(count: 1)")]
    [InlineData("Shop.Tests.Orders", "Saves", "An empty order is saved", "Orders.An empty order is saved")]
    [InlineData("Shop.Tests.Orders+WhenEmpty", "Saves", "", "Orders.WhenEmpty.Saves")]
    [InlineData("Shop.Tests.Box<System.Int32>", "Adds", "", "Box<System.Int32>.Adds")]
    [InlineData("", "Loose", "", "Loose")]
    public void EachCaseIsNamedAsThePaneNamesIt(string className, string method, string @case, string name)
    {
        var tally = new TestRepeatTally();
        Run(tally, Result(method, TestOutcome.Failed, @case, className: className));

        Assert.Equal(name, Assert.Single(tally.Lines()).Name);
    }

    [Fact]
    public void CasesOfOneTestAreCountedApart()
    {
        var tally = new TestRepeatTally();
        Run(tally, Result("Many", TestOutcome.Passed, "(1)"), Result("Many", TestOutcome.Failed, "(2)"));
        Run(tally, Result("Many", TestOutcome.Passed, "(1)"), Result("Many", TestOutcome.Passed, "(2)"));

        Assert.Equal(["Orders.Many(2): passed 1 of 2"], tally.NotAlwaysPassed().Select(line => line.Text));
    }
}
