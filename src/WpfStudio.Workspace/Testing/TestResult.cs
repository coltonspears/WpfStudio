using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Testing;

public enum TestOutcome { NotRun, Running, Passed, Skipped, Failed }

/// <summary>
/// What one test did. <paramref name="ClassName"/> is the type's full name with nested types after a plus, as test adapters write it, and
/// <paramref name="Case"/> tells one run of a parameterized method from another: its arguments or its own title, empty for a plain test.
/// <paramref name="Title"/> is the name a filter picks this one run out by, as the results file gives it: the display name for xUnit and
/// MSTest, and the full name with its arguments for NUnit. <paramref name="Framework"/> is the framework that ran it, when the file says.
/// </summary>
public sealed record TestResult(string ClassName, string Method, string Case, TestOutcome Outcome, TimeSpan Duration, string Message = "", string StackTrace = "", string Output = "",
    string Title = "", TestFramework? Framework = null);

/// <summary>A test method as it is addressed in a run, whatever its parameters.</summary>
public readonly record struct TestName(string ClassName, string Method)
{
    public string FullName => ClassName + "." + Method;
}
