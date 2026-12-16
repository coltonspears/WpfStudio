using System.Text;

namespace WpfStudio.Workspace.Testing;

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

    private static string Escape(string value)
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
