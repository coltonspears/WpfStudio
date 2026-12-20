using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>One option the workbench offers: the flag, its name as C# writes it, and a line saying what it does.</summary>
public sealed record RegexWorkbenchOption(RegexOptions Flag, string Name, string Note);

/// <summary>Why an option cannot be used with the others or with the pattern; null when it can.</summary>
public sealed record RegexWorkbenchOptionState(RegexWorkbenchOption Option, string? DisabledReason)
{
    public bool IsEnabled => DisabledReason is null;
}

/// <summary>
/// The options the workbench offers and which of them can be used together. ECMAScript only combines with IgnoreCase,
/// Multiline and CultureInvariant; NonBacktracking cannot run right to left (RightToLeft wins, so neither box is ever stuck),
/// and refuses some constructs, which only the engine knows exactly, so it is asked. The user's choice is kept as typed: an option that cannot apply is simply left out
/// of <see cref="Effective"/>, and comes back when the conflict goes away.
/// </summary>
public static class RegexWorkbenchOptionRules
{
    public static IReadOnlyList<RegexWorkbenchOption> All { get; } =
    [
        new(RegexOptions.IgnoreCase, "IgnoreCase", "Upper and lower case letters match each other."),
        new(RegexOptions.Multiline, "Multiline", "^ and $ match at the start and end of every line, not only of the text."),
        new(RegexOptions.Singleline, "Singleline", "The dot matches line breaks too."),
        new(RegexOptions.ExplicitCapture, "ExplicitCapture", "Only named groups capture; plain ( ) only groups."),
        new(RegexOptions.IgnorePatternWhitespace, "IgnorePatternWhitespace", "Spaces and line breaks in the pattern are ignored, and # starts a comment."),
        new(RegexOptions.CultureInvariant, "CultureInvariant", "Ignoring case follows no particular language (no Turkish dotless i)."),
        new(RegexOptions.RightToLeft, "RightToLeft", "Searches from the end of the text towards its start."),
        new(RegexOptions.NonBacktracking, "NonBacktracking", "Matching time grows only with the length of the text; some constructs are not allowed."),
        new(RegexOptions.ECMAScript, "ECMAScript", "JavaScript-compatible behaviour of classes like \\w and of backreferences."),
    ];

    /// <summary>Every flag the workbench offers; anything else read from code is dropped.</summary>
    public static RegexOptions Offered { get; } = All.Aggregate(RegexOptions.None, (flags, option) => flags | option.Flag);

    private const RegexOptions EcmaCompatible = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.ECMAScript;

    /// <summary>Each option with the reason it cannot be used now, given what was chosen and the pattern.</summary>
    public static IReadOnlyList<RegexWorkbenchOptionState> Evaluate(RegexOptions chosen, string pattern) =>
        All.Select(option => new RegexWorkbenchOptionState(option, ReasonDisabled(option.Flag, chosen, pattern))).ToArray();

    /// <summary>The options that actually apply: the chosen ones minus those that cannot be used.</summary>
    public static RegexOptions Effective(RegexOptions chosen, string pattern)
    {
        var effective = chosen & Offered;
        foreach (var option in All)
            if ((effective & option.Flag) != 0 && ReasonDisabled(option.Flag, effective, pattern) is not null) effective &= ~option.Flag;
        return effective;
    }

    /// <summary>Why <paramref name="flag"/> cannot be used with <paramref name="chosen"/> and the pattern, or null.</summary>
    public static string? ReasonDisabled(RegexOptions flag, RegexOptions chosen, string pattern)
    {
        if (flag != RegexOptions.ECMAScript && (chosen & RegexOptions.ECMAScript) != 0 && (flag & EcmaCompatible) == 0)
            return "ECMAScript can only be combined with IgnoreCase, Multiline and CultureInvariant.";
        if (flag == RegexOptions.NonBacktracking)
        {
            if ((chosen & RegexOptions.RightToLeft) != 0) return "NonBacktracking cannot search right to left.";
            return NonBacktrackingRefusal(pattern, chosen);
        }
        return null;
    }

    /// <summary>
    /// The engine's own words when it refuses the pattern with NonBacktracking (a backreference, a look-around, an atomic or
    /// balancing group, a conditional, \G), or null. An invalid pattern is not NonBacktracking's fault, so it says nothing then.
    /// </summary>
    public static string? NonBacktrackingRefusal(string pattern, RegexOptions chosen)
    {
        var options = (chosen & (RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.ExplicitCapture
            | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)) | RegexOptions.NonBacktracking;
        try
        {
            _ = new Regex(pattern, options);
            return null;
        }
        catch (NotSupportedException exception)
        {
            return exception.Message;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
