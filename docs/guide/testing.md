# Tests and benchmarks

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#tests)

[Watch the full demo](walkthroughs/testing.mp4) · 5 minutes · All 8 topics in one narrated video

**In this chapter**

- [Run and narrow a test suite](#run-and-narrow-a-test-suite)
- [Run tests affected by an edit](#run-tests-affected-by-an-edit)
- [Configure a test run](#configure-a-test-run)
- [Filter a suite with a playlist](#filter-a-suite-with-a-playlist)
- [Investigate an intermittent failure](#investigate-an-intermittent-failure)
- [Find untested branches](#find-untested-branches)
- [Prepare a recorded UI test](#prepare-a-recorded-ui-test)
- [Configure a benchmark comparison](#configure-a-benchmark-comparison)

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

## Configure a benchmark comparison

[Watch the clip](clips/benchmarks.mp4) · 27 seconds · Setup tour · Requires a newer build than 0.1.19

Start with a project that references BenchmarkDotNet and forwards command-line arguments to BenchmarkSwitcher. The clip shows which controls to set and how the empty catalog explains a missing dependency.

1. Open Benchmarks and check the project list.
2. Choose a job and decide whether to measure allocations.
3. Set a regression threshold and comparison run before measuring.

Run Dry to check discovery and arguments before a longer Release job. The entry point must pass arguments to BenchmarkDotNet. A fixed BenchmarkRunner call can ignore the switches and leave the IDE without a report.

Compare the same method, parameters and job on the same machine. Check the baseline, allocation settings and measurement spread before calling a difference a regression.
