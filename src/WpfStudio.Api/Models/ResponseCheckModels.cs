namespace WpfStudio.Api.Models;

/// <summary>The part of a response a test looks at.</summary>
public enum TestSubject { Status, ResponseTime, Header, Body, JsonValue }

/// <summary>How a test compares what it found with what was expected. Which ones a subject allows is in <see cref="ResponseTestRules"/>.</summary>
public enum TestOperator { Equals, NotEquals, OneOf, IsSuccess, LessThan, GreaterThan, Exists, NotExists, Contains, NotContains, Matches, HasType, HasLength }

/// <summary>
/// One check on a response, such as "status equals 200" or "JSON $.items has length 3". Declared rather than scripted:
/// nothing in a collection someone sends you can run code.
/// </summary>
public sealed class ResponseTest
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public bool Enabled { get; set; } = true;
    public TestSubject Subject { get; set; } = TestSubject.Status;
    /// <summary>The header's name, or the JSON path; unused for the other subjects.</summary>
    public string Target { get; set; } = "";
    public TestOperator Operator { get; set; } = TestOperator.Equals;
    /// <summary>What to compare with; <c>{{variables}}</c> are filled in.</summary>
    public string Expected { get; set; } = "";
}

/// <summary>Where a captured value comes from.</summary>
public enum CaptureSource { JsonValue, Header, Regex, Body, Status }

/// <summary>Stores a value from the response in a variable, so a sign-in request can hand its token to the requests after it.</summary>
public sealed class ResponseCapture
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public bool Enabled { get; set; } = true;
    public string Variable { get; set; } = "";
    public CaptureSource Source { get; set; } = CaptureSource.JsonValue;
    /// <summary>The JSON path, header name or regular expression; unused for the whole body and the status.</summary>
    public string Expression { get; set; } = "";
    /// <summary>The variable is created as a secret: masked on screen, protected on disk and left out of exports.</summary>
    public bool Secret { get; set; }
}

/// <summary>What each kind of test can be asked, and how tests are worded in results and reports.</summary>
public static class ResponseTestRules
{
    public static IReadOnlyList<string> JsonTypes { get; } = ["string", "number", "integer", "boolean", "object", "array", "null"];

    public static IReadOnlyList<TestOperator> OperatorsFor(TestSubject subject) => subject switch
    {
        TestSubject.Status => [TestOperator.Equals, TestOperator.NotEquals, TestOperator.OneOf, TestOperator.IsSuccess, TestOperator.LessThan],
        TestSubject.ResponseTime => [TestOperator.LessThan],
        TestSubject.Header => [TestOperator.Exists, TestOperator.NotExists, TestOperator.Equals, TestOperator.Contains, TestOperator.Matches],
        TestSubject.Body => [TestOperator.Contains, TestOperator.NotContains, TestOperator.Equals, TestOperator.Matches],
        _ => [TestOperator.Exists, TestOperator.NotExists, TestOperator.Equals, TestOperator.NotEquals, TestOperator.Contains, TestOperator.NotContains, TestOperator.Matches,
            TestOperator.HasType, TestOperator.HasLength, TestOperator.GreaterThan, TestOperator.LessThan],
    };

    /// <summary>A header test names a header and a JSON test a path; the others look at the whole of their subject.</summary>
    public static bool NeedsTarget(TestSubject subject) => subject is TestSubject.Header or TestSubject.JsonValue;

    public static bool NeedsExpected(TestOperator op) => op is not (TestOperator.Exists or TestOperator.NotExists or TestOperator.IsSuccess);

    public static bool NeedsExpression(CaptureSource source) => source is CaptureSource.JsonValue or CaptureSource.Header or CaptureSource.Regex;

    public static string Label(TestSubject subject) => subject switch
    {
        TestSubject.Status => "Status",
        TestSubject.ResponseTime => "Response time",
        TestSubject.Header => "Header",
        TestSubject.Body => "Body",
        _ => "JSON value",
    };

    public static string Label(TestOperator op, TestSubject subject) => op switch
    {
        TestOperator.Equals => "equals",
        TestOperator.NotEquals => "does not equal",
        TestOperator.OneOf => "is one of",
        TestOperator.IsSuccess => "is a success (2xx)",
        TestOperator.LessThan => subject == TestSubject.ResponseTime ? "is below (ms)" : "is less than",
        TestOperator.GreaterThan => "is greater than",
        TestOperator.Exists => "exists",
        TestOperator.NotExists => "does not exist",
        TestOperator.Contains => "contains",
        TestOperator.NotContains => "does not contain",
        TestOperator.Matches => "matches (regex)",
        TestOperator.HasType => "has type",
        _ => "has length",
    };

    public static string Label(CaptureSource source) => source switch
    {
        CaptureSource.JsonValue => "JSON value",
        CaptureSource.Header => "Header",
        CaptureSource.Regex => "Regex group in the body",
        CaptureSource.Body => "Whole body",
        _ => "Status code",
    };

    /// <summary>"Status equals 200", "Header Content-Type contains json": the test in words, for results and reports.</summary>
    public static string Describe(ResponseTest test)
    {
        var subject = Label(test.Subject) + (NeedsTarget(test.Subject) && test.Target.Trim().Length > 0 ? " " + test.Target.Trim() : "");
        var op = test.Subject == TestSubject.ResponseTime && test.Operator == TestOperator.LessThan ? "is below" : Label(test.Operator, test.Subject).Replace(" (regex)", "", StringComparison.Ordinal);
        var expected = NeedsExpected(test.Operator) ? " " + test.Expected.Trim() + (test.Subject == TestSubject.ResponseTime ? " ms" : "") : "";
        return subject + " " + op + expected;
    }

    /// <summary>The operator a subject starts with, and the one a test falls back to when its own does not fit the subject.</summary>
    public static TestOperator DefaultOperator(TestSubject subject) => OperatorsFor(subject)[0];
}
