using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Templates;

/// <summary>
/// The conditions in the text of templates, such as <c>$targetframeworkversion$ >= 3.5</c>.
/// </summary>
internal static partial class TemplateCondition
{
    /// <summary>
    /// Whether a condition holds.
    /// </summary>
    /// <param name="text">The condition.</param>
    /// <param name="values">What stands for each parameter.</param>
    public static bool Holds(string text, IReadOnlyDictionary<string, string> values)
    {
        var parts = Comparison().Match(text);
        if (!parts.Success)
        {
            return ValueOf(text, values).Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        var order = Compare(ValueOf(parts.Groups["left"].Value, values), ValueOf(parts.Groups["right"].Value, values));

        return parts.Groups["sign"].Value switch
        {
            "==" => order == 0,
            "!=" => order != 0,
            ">=" => order >= 0,
            "<=" => order <= 0,
            ">"  => order > 0,
            _    => order < 0
        };
    }

    private static string ValueOf(string text, IReadOnlyDictionary<string, string> values) =>
        values.GetValueOrDefault(text.Trim(), text.Trim()).Trim('"');

    private static int Compare(string left, string right) => VersionOf(left) is { } first && VersionOf(right) is { } second
        ? first.CompareTo(second)
        : string.Compare(left, right, StringComparison.OrdinalIgnoreCase);

    private static Version? VersionOf(string text) => Version.TryParse(text.Contains('.', StringComparison.Ordinal) ? text : text + ".0", out var version)
        ? version
        : null;

    [GeneratedRegex("^(?<left>.*?)(?<sign>==|!=|>=|<=|>|<)(?<right>.*)$")]
    private static partial Regex Comparison();
}
