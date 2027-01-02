namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Finds where a new line begins.
/// </summary>
public static class EnterTyping
{
    /// <summary>
    /// Finds what Enter changes.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <param name="place">The place.</param>
    /// <returns>Null when the new line begins where the line before does.</returns>
    public static TypingEdit? Enter(LanguageRules rules, TypingPlace place)
    {
        var rule = rules.EnterRules.FirstOrDefault(rule => Fits(rule, place));
        var indent = rule?.Indent ?? FindIndent(rules, place);
        var append = rule?.Append ?? "";
        var remove = rule?.Remove ?? 0;
        if (indent == EnterIndent.None && append.Length == 0 && remove == 0)
        {
            return null;
        }

        var margin = place.Margin;
        var own = indent switch
        {
            EnterIndent.Indent or EnterIndent.IndentOutdent => margin + place.Indent,
            EnterIndent.Outdent                             => margin.Shorten(place.Indent),
            _                                               => margin
        };
        var text = place.NewLine + own[..Math.Max(0, own.Length - remove)] + append;
        var below = indent == EnterIndent.IndentOutdent ? place.NewLine + margin : "";

        return new TypingEdit(place.Caret, 0, text + below, place.Caret + text.Length);
    }

    private static bool Fits(EnterRule rule, TypingPlace place) =>
        rule.Before.Fits(place.Before)
        && (rule.After is null || rule.After.Fits(place.After))
        && (rule.Previous is null || rule.Previous.Fits(place.Previous));

    private static EnterIndent FindIndent(LanguageRules rules, TypingPlace place)
    {
        var before = place.Before.TrimEnd();
        var after = place.After.TrimStart();
        if (rules.Brackets.FirstOrDefault(pair => before.EndsWith(pair.Open, StringComparison.Ordinal)) is { } bracket)
        {
            return after.StartsWith(bracket.Close, StringComparison.Ordinal) ? EnterIndent.IndentOutdent : EnterIndent.Indent;
        }

        return rules.IncreaseIndent.Fits(place.Before) || rules.IndentNextLine.Fits(place.Before) ? EnterIndent.Indent : EnterIndent.None;
    }
}
