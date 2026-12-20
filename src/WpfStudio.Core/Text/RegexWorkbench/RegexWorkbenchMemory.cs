using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>An expression the user saved under a name, to load again later in the same workspace.</summary>
public sealed record RegexWorkbenchSavedExpression(string Name, string Pattern, RegexOptions Options, string Replacement = "");

/// <summary>
/// What the workbench remembers per workspace: the last pattern, its options, sample text, replacement and timeout, and
/// the saved expressions. It is kept in the WpfStudio profile (not the repository) through <see cref="WorkspaceStateStore{T}"/>.
/// </summary>
public sealed record RegexWorkbenchMemory(string Pattern, RegexOptions Options, string Sample, string Replacement, double TimeoutSeconds, List<RegexWorkbenchSavedExpression> Saved)
{
    /// <summary>At most this many expressions are saved per workspace.</summary>
    public const int MaxSaved = 20;
    /// <summary>Sample text is remembered up to this many characters (64 KB); the rest is not kept.</summary>
    public const int MaxRememberedSample = 64 * 1024;

    public static RegexWorkbenchMemory Empty { get; } = new("", RegexOptions.None, "", "", 2, []);

    /// <summary>A copy fit to write: the sample cut to 64 KB (never between the halves of a surrogate pair), unknown flags dropped.</summary>
    public RegexWorkbenchMemory ForStorage()
    {
        var sample = Sample.Length <= MaxRememberedSample ? Sample : Sample[..(char.IsHighSurrogate(Sample[MaxRememberedSample - 1]) ? MaxRememberedSample - 1 : MaxRememberedSample)];
        return this with { Sample = sample, Options = Options & RegexWorkbenchOptionRules.Offered, Saved = Saved.Take(MaxSaved).ToList() };
    }

    /// <summary>
    /// Adds the expression, or replaces the one with the same name (names are compared without case). The list stays in name
    /// order. Null with a sentence for the user when the name is empty or the list is full.
    /// </summary>
    public static List<RegexWorkbenchSavedExpression>? Save(IReadOnlyList<RegexWorkbenchSavedExpression> saved, RegexWorkbenchSavedExpression expression, out string? problem)
    {
        problem = null;
        var name = expression.Name.Trim();
        if (name.Length == 0)
        {
            problem = "Type a name for the expression first.";
            return null;
        }
        var list = saved.Where(item => !string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (list.Count >= MaxSaved)
        {
            problem = $"Up to {MaxSaved} expressions can be saved in a workspace. Delete one first.";
            return null;
        }
        list.Add(expression with { Name = name });
        list.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>The list without the expression of that name.</summary>
    public static List<RegexWorkbenchSavedExpression> Delete(IReadOnlyList<RegexWorkbenchSavedExpression> saved, string name) =>
        saved.Where(item => !string.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
}
