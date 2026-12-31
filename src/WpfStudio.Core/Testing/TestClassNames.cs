using System.Text.RegularExpressions;

namespace WpfStudio.Core.Testing;

/// <summary>How a class and the class with its tests are named after each other: Prices, and PricesTests or PricesRoundingTests.</summary>
public static partial class TestClassNames
{
    private const string Endings = "Tests|Test|Specs|Spec|Facts|Fixture|Should";

    /// <summary>The name for a new class with the tests of a type.</summary>
    public static string For(string type) => type + "Tests";

    public static bool IsTestClass(string name) => TestName().IsMatch(name);

    /// <summary>
    /// The types a test class can be about, the likeliest first: its name without the ending, and then with fewer of its last words, as
    /// PricesRoundingTests is about Prices.
    /// </summary>
    public static IReadOnlyList<string> Tested(string testClass)
    {
        if (TestName().Match(testClass) is not { Success: true } match) return [];
        var words = Words().Matches(match.Groups["about"].Value).Select(word => word.Value).ToArray();
        return [.. Enumerable.Range(0, words.Length).Select(left => string.Concat(words[..^left]))];
    }

    /// <summary>
    /// Finds the names of the classes that test a type: with nothing between its name and the ending, or with further words. The words
    /// start with a capital, so that the tests of Rowing are not taken for those of Row.
    /// </summary>
    public static Regex TestsOf(string type) => new($@"^{Regex.Escape(type)}(?:_?[A-Z0-9]\w*?)??_?(?:{Endings})$", RegexOptions.CultureInvariant);

    [GeneratedRegex($@"^(?<about>\w*?[^\W_])_?(?:{Endings})$", RegexOptions.CultureInvariant)]
    private static partial Regex TestName();

    [GeneratedRegex(@"[A-Z0-9]+(?![a-z])|[A-Z]?[a-z0-9]+|_|\w", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
