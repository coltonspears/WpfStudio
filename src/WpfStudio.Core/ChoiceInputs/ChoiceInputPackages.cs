using System.Text.RegularExpressions;
using WpfStudio.Core.Packages;

namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// The package ID and version the Packages pane installs, checked as they are typed with the rules <c>dotnet add package</c>
/// is given them by: an ID of letters, digits, dots, hyphens and underscores, and an exact version of two to four numbers.
/// </summary>
public static partial class ChoiceInputPackages
{
    public const int MaximumIdLength = 100;

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>An exact version, such as 8.4.2 or 9.0.0-preview.1: what the pane can install.</summary>
    public static bool IsExactVersion(string? version) => version is not null && ExactVersionPattern().IsMatch(version);

    /// <summary>Why the typed ID would be refused, as a sentence; null when it is fine or nothing has been typed.</summary>
    public static string? IdProblem(string? id)
    {
        var text = (id ?? "").Trim();
        if (text.Length == 0 || IsValidId(text)) return null;
        if (text.Length > MaximumIdLength) return $"A package ID has at most {MaximumIdLength} characters.";
        if (!char.IsAsciiLetterOrDigit(text[0])) return "A package ID starts with a letter or a digit.";
        var bad = text.First(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'));
        return bad == ' ' ? "A package ID has no spaces. Search for words on the Browse tab, then choose the package."
            : $"A package ID cannot contain “{bad}”: use letters, digits, dots, hyphens or underscores.";
    }

    /// <summary>Why the typed version cannot be installed from the pane, as a sentence; null when it can or nothing has been typed.</summary>
    public static string? VersionProblem(string? version)
    {
        var text = (version ?? "").Trim();
        if (text.Length == 0 || IsExactVersion(text)) return null;
        if (text.Contains('*', StringComparison.Ordinal)) return "A floating version such as 1.* is not installed from here. Choose an exact version, or write the float in the project file.";
        if (text[0] is '[' or '(') return "A version range is not installed from here. Choose an exact version, or write the range in the project file.";
        if (text.StartsWith("$(", StringComparison.Ordinal)) return "An MSBuild property is not installed from here. Choose an exact version.";
        if (text.All(char.IsAsciiDigit)) return $"Write at least two numbers, such as {text}.0.";
        return $"“{text}” is not a version. Choose one from the list, or type one such as 8.4.2 or 9.0.0-preview.1.";
    }

    /// <summary>
    /// A warning, not a refusal, for an exact version the feed's list does not hold: another source may still have it, but
    /// restore fails if none does. Null when the list was not read or holds the version.
    /// </summary>
    public static string? UnlistedNote(string? version, IReadOnlyCollection<string> listed)
    {
        var text = (version ?? "").Trim();
        if (listed.Count == 0 || !IsExactVersion(text) || listed.Any(item => PackageVersions.AreEqual(item, text))) return null;
        return $"The feed does not list {text}. Restore fails unless another package source has it.";
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\d+(?:\.\d+){1,3}(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?(?:\+[A-Za-z0-9.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactVersionPattern();
}
