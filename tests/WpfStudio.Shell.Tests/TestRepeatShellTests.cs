using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Testing;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace.Testing;
using static WpfStudio.Shell.Tests.TestRepeatShell;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Run until failure and the flaky check in the Tests pane, and for agents. dotnet build and dotnet test are replaced by
/// <see cref="TestRepeatFakeRunner"/>, which says what each test does in each run, so no process starts.
/// </summary>
[Collection(TestRunCollection.Name)]
public sealed class TestRepeatShellTests
{
    [Fact]
    public Task RunUntilFailureBuildsOnceStopsAtTheRunThatFailedAndKeepsItsResults() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        await RunAllOnceAsync(tests);
        var ships = Row(tests, "Ships").Result;

        // Nothing selected and no playlist shown: nothing to run.
        tests.SelectedRow = null;
        var idle = new TestRepeatFakeRunner(TestRepeatShell.Tests);
        using (idle.Substitute()) await tests.RunUntilFailureCommand.ExecuteAsync(null);
        Assert.Equal("Select a test, a class or a project first, or choose a playlist", shell.Status);
        Assert.Equal((0, 0), (idle.Builds, idle.Runs));

        var statuses = new List<string>();
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(shell.Status)) statuses.Add(shell.Status);
        };
        tests.RepeatCount = 10;
        tests.SelectedRow = Class(tests, "CartTests");
        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests) { Outcome = (name, run) => name == "Shop.CartTests.Saves" && run == 3 ? TestOutcome.Failed : TestOutcome.Passed };
        using (runner.Substitute()) await tests.RunUntilFailureCommand.ExecuteAsync(null);

        Assert.Equal("Run 3 of 10 failed: 1 of 2 tests failed. The list shows that run.", shell.Status);
        Assert.Equal((1, 3), (runner.Builds, runner.Runs));
        Assert.All(runner.Asked, asked => Assert.Equal(["Shop.CartTests.Adds", "Shop.CartTests.Saves"], asked));
        Assert.Contains("Run 2 of 10 · running the tests of Shop…", statuses);
        Assert.Contains("Run 3 of 10 · running the tests of Shop…", statuses);
        Assert.DoesNotContain("Run 4 of 10 · running the tests of Shop…", statuses);
        // The list shows the run that failed; the test that was not run keeps its own result.
        Assert.Equal(TestOutcome.Failed, Row(tests, "Saves").Outcome);
        Assert.Equal("Shop.CartTests.Saves failed in run 3", Row(tests, "Saves").Result!.Message);
        Assert.Equal(TestOutcome.Passed, Row(tests, "Adds").Outcome);
        Assert.Same(ships, Row(tests, "Ships").Result);
        Assert.Equal("1 failed · 2 passed", tests.Status);
        Assert.False(tests.IsRunning);
        // Run until failure shows no report: the list is the report.
        Assert.Null(tests.RepeatReport);

        // A run of a test that never fails goes on to the end.
        tests.RepeatCount = 5;
        var passing = new TestRepeatFakeRunner(TestRepeatShell.Tests);
        using (passing.Substitute()) await tests.RunUntilFailureCommand.ExecuteAsync(Row(tests, "Ships"));
        Assert.Equal("All 5 runs passed", shell.Status);
        Assert.Equal((1, 5), (passing.Builds, passing.Runs));
        Assert.All(passing.Asked, asked => Assert.Equal(["Shop.OrderTests.Ships"], asked));
    });

    [Fact]
    public Task WithAPlaylistShownItsTestsAreTheOnesRunAgainAndAgain() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        await test.CreateFileAsync("Smoke.playlist", TestPlaylistFile.Create(["Shop.CartTests.Adds", "Shop.OrderTests.Ships"]));
        await RunAllOnceAsync(tests);
        tests.IsShown = true;
        tests.IsPlaylistPickerOpen = true;
        await WaitForAsync(() => tests.PlaylistChoices.Any(choice => choice.Label == "Smoke"));
        tests.IsPlaylistPickerOpen = false;
        tests.SelectedPlaylist = tests.PlaylistChoices.Single(choice => choice.Label == "Smoke");
        await WaitForAsync(() => tests.IsPlaylistShown);
        tests.RepeatCount = 5;

        // The toolbar's button runs the playlist, whatever is selected.
        tests.SelectedRow = Row(tests, "Saves");
        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests);
        using (runner.Substitute()) await tests.RunUntilFailureCommand.ExecuteAsync(null);
        Assert.Equal("All 5 runs passed", shell.Status);
        Assert.Equal((1, 5), (runner.Builds, runner.Runs));
        Assert.All(runner.Asked, asked => Assert.Equal(["Shop.CartTests.Adds", "Shop.OrderTests.Ships"], asked));

        // A class's context menu runs its tests that are in the playlist.
        var cart = new TestRepeatFakeRunner(TestRepeatShell.Tests);
        using (cart.Substitute()) await tests.CheckForFlakyTestsCommand.ExecuteAsync(Class(tests, "CartTests"));
        Assert.Equal("Flaky check: every test passed in all 5 runs", shell.Status);
        Assert.All(cart.Asked, asked => Assert.Equal(["Shop.CartTests.Adds"], asked));
        // Nothing to report.
        Assert.Null(tests.RepeatReport);
    });

    [Fact]
    public Task TheFlakyCheckListsEachTestThatDidNotPassEveryTimeWithHowOftenItPassed() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        await RunAllOnceAsync(tests);
        tests.RepeatCount = 10;
        tests.SelectedRow = Class(tests, "CartTests");
        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests) { Outcome = (name, run) => name == "Shop.CartTests.Saves" && run % 3 == 0 ? TestOutcome.Failed : TestOutcome.Passed };
        using (runner.Substitute()) await tests.CheckForFlakyTestsCommand.ExecuteAsync(null);

        Assert.Equal((1, 10), (runner.Builds, runner.Runs));
        Assert.Equal("Flaky check: 1 test did not pass every time in 10 runs", shell.Status);
        var report = Assert.IsType<TestRepeatReportViewModel>(tests.RepeatReport);
        Assert.True(tests.IsPlaylistPanelShown);
        Assert.Equal("Flaky check of CartTests: 10 runs", report.Title);
        Assert.Equal("1 of 2 tests did not pass every time. Select one to see the first time it failed.", report.Summary);
        var line = Assert.Single(report.Lines);
        Assert.Equal(("CartTests.Saves: passed 7 of 10", "3 failed, first failed in run 3"), (line.Text, line.Detail));
        // Its first failure is there at once, and the test one click away.
        Assert.Same(line, report.SelectedLine);
        Assert.Equal(("CartTests.Saves first failed in run 3", "Shop.CartTests.Saves failed in run 3"), (report.FailureTitle, report.FailureMessage));
        await report.GoToTestCommand.ExecuteAsync(line);
        // Without the language service the test's declaration is not known, and the status says so.
        Assert.Equal("The declaration of Saves is not known", shell.Status);
        // The list shows the last run, in which it passed.
        Assert.Equal(TestOutcome.Passed, Row(tests, "Saves").Outcome);

        report.CloseCommand.Execute(null);
        Assert.Null(tests.RepeatReport);
        Assert.False(tests.IsPlaylistPanelShown);
    });

    [Fact]
    public Task StopEndsTheRunsAndKeepsWhatTheRunsBeforeFound() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        await RunAllOnceAsync(tests);
        tests.RepeatCount = 10;
        tests.SelectedRow = Class(tests, "CartTests");

        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests) { WaitsInRun = 2 };
        using (runner.Substitute())
        {
            var running = tests.RunUntilFailureCommand.ExecuteAsync(null);
            await runner.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(tests.IsRunning);
            Assert.Equal("Run 2 of 10 · running the tests of Shop…", shell.Status);
            shell.CancelOperationCommand.Execute(null);
            await running.WaitAsync(TimeSpan.FromSeconds(30));
        }
        Assert.Equal("Stopped after 1 of 10 runs, which passed", shell.Status);
        Assert.Equal(2, runner.Runs);
        Assert.False(tests.IsRunning);
        Assert.Equal("3 passed", tests.Status);

        // Stopped in its first run, the flaky check has nothing to report.
        var first = new TestRepeatFakeRunner(TestRepeatShell.Tests) { WaitsInRun = 1 };
        using (first.Substitute())
        {
            var checking = tests.CheckForFlakyTestsCommand.ExecuteAsync(null);
            await first.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
            shell.CancelOperationCommand.Execute(null);
            await checking.WaitAsync(TimeSpan.FromSeconds(30));
        }
        Assert.Equal("Test run cancelled", shell.Status);
        Assert.Equal(1, first.Runs);
        Assert.Null(tests.RepeatReport);
        Assert.Equal("3 passed", tests.Status);
    });

    [Fact]
    public Task AnAgentRunsTestsAgainAndAgainAndIsToldHowOftenEachPassed() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        var project = await OpenAsync(test);
        await RunAllOnceAsync(tests);
        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests) { Outcome = (name, run) => name == "Shop.CartTests.Saves" && run == 2 ? TestOutcome.Failed : TestOutcome.Passed };
        StudioTestRun result;
        using (runner.Substitute())
            result = await ((IAgentIdeShell)shell).RunRepeatedTestsForAgentAsync([new(project, "Shop.CartTests")], failedOnly: false, repeat: 4, stopOnFailure: false,
                saveDocuments: true, new Progress<StudioProgress>(_ => { }), CancellationToken.None);

        Assert.Equal((1, 4), (runner.Builds, runner.Runs));
        Assert.True(result.Completed);
        Assert.Equal("Flaky check: 1 test did not pass every time in 4 runs", result.Status);
        var repeat = Assert.IsType<StudioTestRepeat>(result.Repeat);
        Assert.Equal((4, 4, 2), (repeat.Requested, repeat.Runs, repeat.FailedRun));
        Assert.Equal([("Saves", 4, 3, 1, 2), ("Adds", 4, 4, 0, 0)], repeat.Tests.Select(one => (one.Method, one.Runs, one.Passed, one.Failed, one.FirstFailedRun)));
        Assert.Equal("Shop.CartTests.Saves failed in run 2", repeat.Tests[0].FirstFailure);
        Assert.Equal(["Adds", "Saves"], result.Tests.Select(one => one.Method).Order(StringComparer.Ordinal));
        // An agent's flaky check leaves the pane as it was.
        Assert.Null(tests.RepeatReport);
    });
}
