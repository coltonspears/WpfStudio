using System.Globalization;
using System.Text.RegularExpressions;
using WpfStudio.Core.Git;

namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// The DevOps workbench's typed values checked as they are typed: a pull request's target branch and linked work items, and
/// the template that names a branch for a work item.
/// </summary>
public static partial class ChoiceInputDevOps
{
    /// <summary>The placeholders <see cref="WpfStudio.Core.DevOps.DevOpsText.BranchName"/> replaces.</summary>
    public static IReadOnlyList<string> Placeholders { get; } = ["{id}", "{title}", "{type}"];

    /// <summary>Templates the settings dropdown offers; any other can be typed.</summary>
    public static IReadOnlyList<string> BranchTemplates { get; } =
        ["feature/{id}-{title}", "bugfix/{id}-{title}", "{type}/{id}-{title}", "{id}-{title}", "work/{id}", "users/me/{id}-{title}"];

    /// <summary>
    /// The work item numbers typed as a list (<c>12, 34</c>, <c>#12</c> or <c>AB#12</c>), each once in the order typed, or the
    /// sentence that says which part is not a number. Nothing typed is an empty list.
    /// </summary>
    public static (IReadOnlyList<int> Numbers, string? Problem) WorkItems(string? text)
    {
        var numbers = new List<int>();
        foreach (var part in (text ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var number = part.Trim().TrimStart('#');
            if (number.StartsWith("AB#", StringComparison.OrdinalIgnoreCase)) number = number[3..];
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
                return (numbers, $"“{part}” is not a work item number. List numbers separated by commas, such as 12, 34.");
            if (!numbers.Contains(value)) numbers.Add(value);
        }
        return (numbers, null);
    }

    /// <summary>The most branches the services' lists hold (1,000); a list this long may be cut short.</summary>
    public const int BranchListLimit = 1000;

    /// <summary>
    /// Why the typed target branch cannot take the pull request; null when it can, when nothing is typed, or when the
    /// remote's branches are not known (an empty list, or one long enough to have been cut short), since then only the
    /// service can say.
    /// </summary>
    public static string? TargetBranchProblem(string? target, IReadOnlyCollection<string> remoteBranches, string sourceBranch)
    {
        var text = (target ?? "").Trim();
        if (text.Length == 0) return null;
        if (string.Equals(text, sourceBranch, StringComparison.Ordinal)) return $"A pull request cannot merge {sourceBranch} into itself. Choose another branch.";
        if (remoteBranches.Count is 0 or >= BranchListLimit - 1 || remoteBranches.Contains(text, StringComparer.Ordinal)) return null;
        return remoteBranches.FirstOrDefault(branch => string.Equals(branch, text, StringComparison.OrdinalIgnoreCase)) is { } match
            ? $"The remote has {match}; branch names are case-sensitive."
            : $"The remote has no branch {text}. Choose one from the list.";
    }

    /// <summary>
    /// Why a pipeline cannot be run on the typed branch: nothing typed, or a name Git would not take (a space, "..", a
    /// trailing slash). A full ref such as <c>refs/tags/v1.0</c> is checked the same way. Null when it can be sent.
    /// </summary>
    public static string? RunBranchProblem(string? branch)
    {
        var text = (branch ?? "").Trim();
        return text.Length == 0 ? "Choose the branch to run on." : GitRefNameRules.Problem(text);
    }

    /// <summary>
    /// A warning, not a refusal, for a name the remote's branch list does not hold: the service may still know it as a tag
    /// or another ref. Null when the list holds it, is not known, may be cut short, or the text is a full ref.
    /// </summary>
    public static string? RunBranchNote(string? branch, IReadOnlyCollection<string> remoteBranches)
    {
        var text = (branch ?? "").Trim();
        if (text.Length == 0 || text.StartsWith("refs/", StringComparison.Ordinal) || remoteBranches.Count is 0 or >= BranchListLimit
            || remoteBranches.Contains(text, StringComparer.Ordinal)) return null;
        return remoteBranches.FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase)) is { } match
            ? $"The remote has {match}; branch names are case-sensitive."
            : $"The remote has no branch {text}. The run starts only if it names a tag or another ref the service knows.";
    }

    /// <summary>Why the template cannot be saved: it must name the work item with {id}. Null when it can.</summary>
    public static string? BranchTemplateProblem(string? template)
    {
        var text = (template ?? "").Trim();
        return text.Contains("{id}", StringComparison.OrdinalIgnoreCase) ? null
            : text.Length == 0 ? "Choose a template. It must contain {id}, such as feature/{id}-{title}."
            : "The template must contain {id}, such as feature/{id}-{title}, so each work item gets a branch of its own.";
    }

    /// <summary>
    /// A warning for braces that are not a placeholder: they are not replaced, and become hyphens in the branch name. Null when
    /// every brace is one of {id}, {title} and {type}.
    /// </summary>
    public static string? BranchTemplateNote(string? template)
    {
        var text = template ?? "";
        foreach (Match match in Braced().Matches(text))
            if (!Placeholders.Contains(match.Value, StringComparer.OrdinalIgnoreCase))
                return $"{match.Value} is not replaced; it becomes hyphens. Use {{id}}, {{title}} or {{type}}.";
        var stray = Braced().Replace(text, "");
        return stray.Contains('{', StringComparison.Ordinal) || stray.Contains('}', StringComparison.Ordinal)
            ? "A brace without its pair is not replaced; it becomes a hyphen. Use {id}, {title} or {type}." : null;
    }

    [GeneratedRegex(@"\{[^{}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex Braced();
}
