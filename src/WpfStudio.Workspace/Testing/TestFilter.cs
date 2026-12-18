using System.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Testing;

/// <summary>The filter that runs one case of a test, or null with the <paramref name="Reason"/> why there is none.</summary>
public sealed record TestCaseFilter(string? Filter, string? Reason);

/// <summary>Writes the <c>--filter</c> expression that runs chosen tests.</summary>
public static class TestFilter
{
    // Windows takes 32,767 characters for a whole command line, and the paths around the filter need some of them.
    private const int MaximumLength = 24_000;

    /// <summary>
    /// The filter for these methods. Too many of them for one command line are named by their class instead, and past that the result is
    /// null: run everything. More tests than were chosen may then run, never fewer.
    /// </summary>
    public static string? ForMethods(IEnumerable<TestName> tests)
    {
        var names = tests.Distinct().ToArray();
        return Join(names.Select(Method).Concat(names.GroupBy(name => name.ClassName, StringComparer.Ordinal).Select(FixtureWithArguments)))
            ?? Join(names.Select(name => name.ClassName).Distinct(StringComparer.Ordinal).Select(Class));
    }

    /// <summary>
    /// The filter for the tests that carry any of these traits, as each framework's adapter reads it: xUnit by the trait's own name, NUnit and
    /// MSTest categories as TestCategory, NUnit properties by name, MSTest priorities as Priority. Null when one of them cannot be picked
    /// out by a filter, which is so for an MSTest TestProperty: run the tests by name then.
    /// </summary>
    public static string? ForTraits(IEnumerable<TestTrait> traits)
    {
        var terms = new List<string>();
        foreach (var trait in traits.Distinct())
        {
            var property = trait switch
            {
                { Framework: TestFramework.XUnit } => trait.Name,
                { Framework: TestFramework.NUnit or TestFramework.MSTest, Name: "Category" } => "TestCategory",
                { Framework: TestFramework.NUnit } => trait.Name,
                { Framework: TestFramework.MSTest, Name: "Priority" } => "Priority",
                _ => null
            };
            if (property is null) return null;
            terms.Add($"{Escape(property)}={Escape(trait.Value)}");
        }
        return Join(terms);
    }

    /// <summary>One method. NUnit puts the arguments of a test case into its full name, so a name that goes on with a bracket counts too.</summary>
    private static string Method(TestName test)
    {
        var name = Escape(test.FullName);
        return $"FullyQualifiedName={name}|FullyQualifiedName~{name}\\(";
    }

    /// <summary>The same methods in an NUnit fixture that takes arguments, which stand between the class and the method: Cart("a").Adds.</summary>
    private static string FixtureWithArguments(IGrouping<string, TestName> tests) =>
        $"(FullyQualifiedName~{Escape(tests.Key)}\\(&({string.Join('|', tests.Select(test => $"FullyQualifiedName~\\).{Escape(test.Method)}"))}))";

    private static string Class(string className) => $"FullyQualifiedName~{Escape(className)}.|FullyQualifiedName~{Escape(className)}\\(";

    private static string? Join(IEnumerable<string> terms)
    {
        var filter = new StringBuilder();
        foreach (var term in terms)
        {
            if (filter.Length > 0) filter.Append('|');
            filter.Append(term);
            if (filter.Length > MaximumLength) return null;
        }
        return filter.Length == 0 ? null : filter.ToString();
    }

    /// <summary>
    /// The filter that runs one case of a parameterized test and no other, as each framework names a case: xUnit by its display name, MSTest
    /// by its Name, both within its method, and NUnit by its full name with the arguments. Without one, <see cref="TestCaseFilter.Reason"/>
    /// says why, and the method runs with all its cases: when <paramref name="cases"/>, the method's cases, hold another with the same name,
    /// when the results did not say which framework ran it, or when a backslash stands before a quote or at the end, which dotnet test
    /// cannot hand on to VSTest unchanged.
    /// </summary>
    public static TestCaseFilter ForCase(TestResult result, IEnumerable<TestResult> cases)
    {
        var title = result.Title;
        if (result.Framework is not { } framework || title.Length == 0) return new(null, "The results do not say how to pick this case out, so all cases of the test run");
        if (cases.Count(other => other.Title == title) > 1) return new(null, "Another case of this test has the same name, so all cases of the test run");
        if (title.Contains("\\\"", StringComparison.Ordinal) || title.EndsWith('\\')) return new(null, "This case's name cannot be put in a filter, so all cases of the test run");
        var method = Escape(result.ClassName + "." + result.Method);
        return new(framework switch
        {
            TestFramework.NUnit => $"FullyQualifiedName={Escape(title)}",
            TestFramework.MSTest => $"FullyQualifiedName={method}&Name={Escape(title)}",
            _ => $"FullyQualifiedName={method}&DisplayName={Escape(title)}"
        }, null);
    }

    /// <summary>
    /// The filter as <c>dotnet test</c> has to be given it. It passes the filter to MSBuild as a property, which ends a value at a comma or a
    /// semicolon and drops quotes, so those are written in MSBuild's own escapes, which it reads back before VSTest sees the filter.
    /// </summary>
    public static string ForMSBuild(string filter)
    {
        var escaped = new StringBuilder(filter.Length);
        foreach (char c in filter)
            escaped.Append(c switch { '%' => "%25", '"' => "%22", ',' => "%2C", ';' => "%3B", _ => c.ToString() });
        return escaped.ToString();
    }

    /// <summary>A value as the VSTest filter language reads it literally: a backslash before each of <c>\ ( ) &amp; | = ! ~</c>.</summary>
    public static string Escape(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c is '\\' or '(' or ')' or '&' or '|' or '=' or '!' or '~') escaped.Append('\\');
            escaped.Append(c);
        }
        return escaped.ToString();
    }
}
