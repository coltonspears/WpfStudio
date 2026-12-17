namespace WpfStudio.Workspace.Testing;

/// <summary>
/// A run of the tests in one project, or in every test project of a solution, that are already built. No filter runs them all. With
/// <paramref name="Coverage"/>, the run also measures which lines the tests reach.
/// </summary>
public sealed record TestRunRequest(string Path, string Configuration = "Debug", string? Filter = null, bool Debug = false, CoverageOptions? Coverage = null);

/// <summary>
/// Something a test run printed: every line, and what it means when it says that a test <paramref name="Finished"/> or that a test host
/// waits for a debugger.
/// </summary>
public sealed record TestRunEvent(string Text, bool IsError, FinishedTest? Finished = null, WaitingTestHost? Waiting = null);

/// <summary>
/// What the run wrote. <paramref name="HasResults"/> is false when it ended before it could, or never ran a test. <paramref name="Coverage"/>
/// is there when coverage was asked for.
/// </summary>
public sealed record TestRunResult(int ExitCode, bool Cancelled, bool HasResults, IReadOnlyList<TestResult> Results, TestCoverage? Coverage = null);
