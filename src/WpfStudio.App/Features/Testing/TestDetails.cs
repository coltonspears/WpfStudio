using System.IO;
using WpfStudio.Core.Text;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>A call in a failure's stack trace, as the pane lists it.</summary>
public sealed record TestFrame(StackFrameText Frame)
{
    public string Call => Frame.Type.Length > 0 ? Frame.Type + "." + Frame.Method : Frame.Method;
    public string Place => Frame.Path is { } path ? Path.GetFileName(path) + (Frame.Line > 0 ? ":" + Frame.Line : "") : "";
    /// <summary>A call without a file is in a library, and only its name is known.</summary>
    public bool HasPlace => Frame.Path is not null;
}

/// <summary>What one test did, for reading beside the list.</summary>
public sealed class TestDetails(TestResult result)
{
    public string Title => result.Case.StartsWith('(') ? result.Method + result.Case : result.Case.Length > 0 ? result.Case : result.Method;

    public string Subtitle => result.ClassName + " · " + result.Outcome switch
    {
        TestOutcome.Passed => "passed in " + TestCounts.Describe(result.Duration),
        TestOutcome.Failed => "failed after " + TestCounts.Describe(result.Duration),
        TestOutcome.Skipped => "skipped",
        _ => "not run"
    };

    public string Message => result.Message;
    public IReadOnlyList<TestFrame> Frames { get; } = StackTraceText.Parse(result.StackTrace).Select(frame => new TestFrame(frame)).ToArray();
    public string Output => result.Output;
    public bool Failed => result.Outcome == TestOutcome.Failed;
    /// <summary>The class, method and case, as a test runner names the test.</summary>
    public string FullName => result.ClassName + "." + result.Method + (result.Case.Length > 0 && !result.Case.StartsWith('(') ? " " + result.Case : result.Case);
    public string StackTrace => result.StackTrace;
    /// <summary>All of it as text, for a bug report.</summary>
    public string Text => string.Join(Environment.NewLine + Environment.NewLine, new[] { result.ClassName + "." + result.Method + (result.Case.Length > 0 ? " " + result.Case : ""), result.Message, result.StackTrace, result.Output }.Where(part => part.Length > 0));
}
