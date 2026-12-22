# Tests and benchmarks

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#tests)

[Watch the full demo](walkthroughs/testing.mp4) · 7 minutes · All 8 topics in one narrated video

**In this chapter**

- [Run and narrow a test suite](#run-and-narrow-a-test-suite)
- [Run tests affected by an edit](#run-tests-affected-by-an-edit)
- [Configure a test run](#configure-a-test-run)
- [Filter a suite with a playlist](#filter-a-suite-with-a-playlist)
- [Investigate an intermittent failure](#investigate-an-intermittent-failure)
- [Find untested branches](#find-untested-branches)
- [Prepare a recorded UI test](#prepare-a-recorded-ui-test)
- [Compare benchmark runs](#compare-benchmark-runs)

## Run and narrow a test suite

[Watch the clip](clips/tests.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Start with one test project. A theory can yield more results than methods. In the example, two facts and a theory with two inputs produce four passing cases.

1. Open Tests and expand the project and class.
2. Filter by Guest to locate GuestLabel. Clear the filter.
3. Choose Run all and check the four passing cases.

Press Ctrl+Shift+T inside a test to run it. Outside a test, that shortcut can run the whole file. Use Debug to stop at an assertion or breakpoint. A failing result includes output and navigable stack frames.

Check the project, playlist and active filters if counts differ. After cancellation, earlier results for tests that were never reached can remain in the list.

## Run tests affected by an edit

[Watch the clip](clips/affected.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Run the full suite once. Change the Label method used by GuestLabel. Choose the baseline deliberately when several branches or unrelated edits are involved.

1. Check which tests call the method you plan to edit.
2. Use Ctrl+Alt+T to run affected tests.
3. Check the selected baseline and the number of affected tests.

Before the first completed run the default comparison uses Git. Later runs normally look at saved changes since the last complete full or affected run. **Since the last commit** selects Git explicitly.

Changes in a declaring file can affect users of the type through project references. XAML, resources, deleted files and project edits can widen the selection. Run the full suite before release.

## Configure a test run

[Watch the clip](clips/test-setup.mp4) · 27 seconds · Setup tour · Requires a newer build than 0.1.19

Use a .runsettings file for shared defaults and the setup form for a local variation. Verify a narrowly selected case before applying the setup to a full suite.

1. Open Tests and choose Run setup.
2. Choose the settings file and add any environment variables.
3. After running a theory, select a case to run or debug on its own.

The command preview shows settings, configuration, framework and extra arguments. Setup applies to the solution’s runs, including coverage and affected tests. A dot on the button flags an active setup.

For a parameterized result, right-click the desired case and choose Run this case. If the runner cannot uniquely identify it, the method runs with all cases and the status explains why.

## Filter a suite with a playlist

[Watch the clip](clips/playlist.mp4) · 29 seconds · Walkthrough · Requires a newer build than 0.1.19

Use the included Guest.playlist with the example OrderTests class. Empty results can mean the fully qualified test names changed or the owning project did not load.

1. Expand the class to see three test methods.
2. Choose a test playlist and open Guest.playlist.
3. Only GuestLabel remains. Check the count before Run all.

Choose All tests to remove the playlist restriction. A playlist limits the counts and the scopes of Run all, Run affected and Run failed. Use the context menu to add or remove test names.

For the example, compare the one GuestLabel method against three methods in the unrestricted list. A theory’s case count appears after running it.

## Investigate an intermittent failure

[Watch the clip](clips/repeat.mp4) · 30 seconds · Walkthrough · Requires a newer build than 0.1.19

Start with a small, repeatable group. Use Run until failure to stop at the first failed pass. Use the flaky check when you want a pass ratio across all runs.

1. Select a test, class or project in the Tests pane.
2. Choose Run tests until they fail and monitor progress.
3. Inspect the final results. Use the flaky check to count failures.

Run until failure stops on a failing iteration. The flaky check summarizes how often each test passed and lets you jump to the first failure. Use the same run setup when comparing two runs.

Choose a small repeat count before increasing it. Watch the status bar and use Stop if side effects or resource consumption become unexpected. A passing sample cannot rule out intermittent failures.

## Find untested branches

[Watch the clip](clips/coverage.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Compare passing tests with the code they actually executed. In the order example, GuestLabel checks the null path. Add a case for a missing path and measure again.

1. Choose Run all tests with coverage.
2. Inspect the editor bars and the coverage summary.
3. Alt+Shift+PageDown moves to the next uncovered stretch.

Green indicates execution, amber indicates partial branch coverage and red marks unreached code. Use Alt+Shift+PageUp to move back. Export Cobertura XML for tooling or HTML for reading.

Dimmed marks are from an earlier version of the file. Rerun after editing. If the tests pass without coverage, check for coverlet.collector or a supported Microsoft.NET.Test.Sdk.

## Prepare a recorded UI test

[Watch the clip](clips/recorder.mp4) · 29 seconds · Setup tour · Requires a newer build than 0.1.19

Choose a small flow such as clicking Increment once and checking the count. Use disposable sample data. The clip shows the recording setup and generation options before a session starts.

1. Choose Record UI test for a WPF startup project.
2. Start with inspection. Record a short interaction, then stop.
3. Pick a test project and driver. Review the generated class.

Prefer AutomationId or x:Name to a positional selector. Use Add AutomationId to strengthen a weak step. Add a check for text, count, visibility or enabled state so the test verifies an outcome.

Password steps read a named environment variable. Verify any list selections and add missing tree, expander or context-menu interactions by hand. Choose FlaUI.UIA3 or UI Automation in a supported test project.

## Compare benchmark runs

[Watch the clip](clips/benchmarks.mp4) · 167 seconds · Walkthrough · Requires a newer build than 0.1.19

Start with a console project that references BenchmarkDotNet and passes Main's arguments on, as `BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args)` does. A fixed `BenchmarkRunner.Run` call ignores the switches the IDE passes and leaves it without a report. Without such a project, the window's list is empty and says what to add. The clip's practice project times three ways of producing a daily sales report, for 100 and 1,000 orders.

1. [Benchmark] methods are measured; the baseline is the one the others are divided by.
2. Choose Tools › Benchmarks. The tree lists each class and method, with its parameters.
3. Choose the Medium job. Short is quicker, but too rough to tell a change from noise.
4. Keep Measure allocations on. A change counts beyond the threshold and both runs' error.
5. Choose Run beside the class. It builds in Release and measures each benchmark.
6. The results: each benchmark's mean, error, allocations, and ratio to the baseline.
7. Choose Pin as baseline: this run stays the one to beat.
8. Double-click BestCustomer to open it, then make it faster: group the orders once.
9. Open Benchmarks again and run the class once more.
10. Set Compare with to Pinned baseline: BestCustomer is faster, and the others stay the same.
11. Alloc change: for 1000 orders, the faster BestCustomer allocates more.
12. Select a result to chart its mean across the runs, with the error shaded.
13. Copy Markdown copies the table for a pull request; Save CSV keeps every number.

Run Dry first to check that every benchmark is found and runs, then Medium or Default to compare runs: with Short's three iterations, the error is often as large as the change you are looking for. Compare the same benchmarks, parameters and job on the same computer, and keep other work off it while they run. A benchmark that moved without a code change is noise until another run agrees.

To run one benchmark from the editor, put the caret in it, press Ctrl+Shift+P and choose Run benchmark at caret: it runs that method, or every benchmark of the class around the caret. A run goes on when you close the window, and Cancel run stops it and every process it started. The window keeps the last 20 results of each benchmark and job in the solution, and each project's pinned baseline however old it is.
