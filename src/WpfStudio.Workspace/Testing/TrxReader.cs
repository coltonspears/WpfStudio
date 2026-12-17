using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Workspace.Testing;

/// <summary>Reads the results file <c>dotnet test --logger trx</c> writes, as xUnit, NUnit and MSTest fill it in.</summary>
public static class TrxReader
{
    private const int MaximumText = 200_000;

    /// <exception cref="XmlException">The file is not XML, as when the run was killed while it was written.</exception>
    public static IReadOnlyList<TestResult> Read(Stream stream)
    {
        // Test output can hold characters XML does not allow, and the logger writes some of them anyway.
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false });
        var root = XDocument.Load(reader).Root;
        if (root is null) return [];
        XNamespace ns = root.Name.Namespace;
        var methods = new Dictionary<string, (string Class, string Method)>(StringComparer.OrdinalIgnoreCase);
        foreach (var test in root.Elements(ns + "TestDefinitions").Elements(ns + "UnitTest"))
            if ((string?)test.Attribute("id") is { } id && test.Element(ns + "TestMethod") is { } method)
                methods[id] = ((string?)method.Attribute("className") ?? "", (string?)method.Attribute("name") ?? "");

        var results = new List<TestResult>();
        foreach (var result in root.Elements(ns + "Results").Descendants(ns + "UnitTestResult"))
        {
            // A data-driven MSTest method is listed with each of its rows inside it.
            if (result.Element(ns + "InnerResults") is not null) continue;
            var title = (string?)result.Attribute("testName") ?? "";
            var (className, name) = methods.GetValueOrDefault((string?)result.Attribute("testId") ?? "");
            if (string.IsNullOrEmpty(className)) (className, name) = Split(title);
            var test = new TestName(PlainClass(className), WithoutArguments(name, className));
            var output = result.Element(ns + "Output");
            var error = output?.Element(ns + "ErrorInfo");
            results.Add(new(test.ClassName, test.Method, CaseOf(title, test), OutcomeOf((string?)result.Attribute("outcome")),
                TimeSpan.TryParse((string?)result.Attribute("duration"), CultureInfo.InvariantCulture, out var duration) ? duration : TimeSpan.Zero,
                Text(error?.Element(ns + "Message")), Text(error?.Element(ns + "StackTrace")),
                string.Join(Environment.NewLine, new[] { Text(output?.Element(ns + "StdOut")), Text(output?.Element(ns + "StdErr")) }.Where(text => text.Length > 0))));
        }
        return results;
    }

    private static string Text(XElement? element) => element?.Value.Trim() is { } text ? text.Length <= MaximumText ? text : text[..MaximumText] + "…" : "";

    private static TestOutcome OutcomeOf(string? outcome) => outcome switch
    {
        "Passed" or "PassedButRunAborted" or "Warning" => TestOutcome.Passed,
        "NotExecuted" or "NotRunnable" or "Inconclusive" or "Pending" or "Disconnected" => TestOutcome.Skipped,
        // The attribute is left out for the first value of its enumeration, which is Error.
        _ => TestOutcome.Failed
    };

    /// <summary>The type without the assembly MSTest adds, the arguments of an NUnit fixture, or those of a generic type.</summary>
    internal static string PlainClass(string className)
    {
        int end = className.AsSpan().IndexOfAny(',', '(', '[');
        return (end < 0 ? className : className[..end]).Trim();
    }

    private static string WithoutArguments(string name, string className)
    {
        // NUnit names the method with its arguments, and some adapters with its class.
        int arguments = name.IndexOf('(');
        var method = (arguments < 0 ? name : name[..arguments]).Trim();
        return method.StartsWith(className + ".", StringComparison.Ordinal) ? method[(className.Length + 1)..] : method;
    }

    /// <summary>What a title says beyond the method: its arguments, or all of it when the test was given a title of its own.</summary>
    internal static string CaseOf(string title, TestName test)
    {
        title = title.Trim();
        if (title.StartsWith(test.FullName, StringComparison.Ordinal)) title = title[test.FullName.Length..];
        else if (title.StartsWith(test.Method, StringComparison.Ordinal)) title = title[test.Method.Length..];
        return title.Trim();
    }

    /// <summary>Takes a full name apart when a result has no definition.</summary>
    internal static (string Class, string Method) Split(string fullName)
    {
        int arguments = fullName.IndexOf('(');
        var name = arguments < 0 ? fullName : fullName[..arguments];
        int dot = name.LastIndexOf('.');
        return dot <= 0 ? ("", name) : (name[..dot], name[(dot + 1)..]);
    }
}
