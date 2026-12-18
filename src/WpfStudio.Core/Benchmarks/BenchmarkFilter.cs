using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// BenchmarkDotNet's --filter. Each pattern is a glob (<c>*</c> any text, <c>?</c> one character), matched without case against a
/// benchmark's name: its namespace, its outer types and its type joined by dots, a generic type with its arguments written as in C#
/// (<c>Shop.Bench&lt;Int32&gt;</c>), then a dot and the method. A benchmark runs when any pattern matches.
/// </summary>
public static class BenchmarkFilter
{
    /// <summary>Every benchmark of the project.</summary>
    public const string Everything = "*";

    /// <summary>
    /// A type as the filter names it, from its namespace and the names of the types from the outermost in, each with its number of
    /// type parameters. Type arguments become a wildcard, since the arguments a generic benchmark runs with are only known when it runs.
    /// </summary>
    public static string TypeFilter(string? space, IEnumerable<(string Name, int Arity)> types)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrEmpty(space)) text.Append(space).Append('.');
        bool first = true;
        foreach (var (name, arity) in types)
        {
            if (!first) text.Append('.');
            first = false;
            text.Append(name);
            if (arity > 0) text.Append("<*>");
        }
        return text.ToString();
    }

    /// <summary>The pattern that runs one method of a type.</summary>
    public static string ForMethod(string typeFilter, string method) => typeFilter + "." + method;

    /// <summary>
    /// The patterns that run every benchmark of one type and nothing else: <c>Type.*</c>, or the type's methods one by one when another
    /// benchmark type is nested in it, which <c>Type.*</c> would also run.
    /// </summary>
    public static IReadOnlyList<string> ForClass(string typeFilter, IReadOnlyList<string> methods, IEnumerable<string> otherTypeFilters)
    {
        var prefix = typeFilter + ".";
        bool nests = otherTypeFilters.Any(other => !string.Equals(other, typeFilter, StringComparison.OrdinalIgnoreCase) && other.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return nests && methods.Count > 0 ? [.. methods.Distinct(StringComparer.Ordinal).Select(method => ForMethod(typeFilter, method))] : [prefix + "*"];
    }

    /// <summary>Whether a benchmark's name matches the glob, as BenchmarkDotNet decides it.</summary>
    public static bool Matches(string pattern, string name) => Regex(pattern).IsMatch(name);

    /// <summary>Whether any of the patterns matches the name.</summary>
    public static bool MatchesAny(IEnumerable<string> patterns, string name) => patterns.Any(pattern => Matches(pattern, name));

    private static Regex Regex(string pattern) => new("^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}
