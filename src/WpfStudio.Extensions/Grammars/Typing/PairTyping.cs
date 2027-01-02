namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Closes brackets and quotes, and puts them around the selection.
/// </summary>
public static class PairTyping
{
    /// <summary>
    /// Finds what typing something changes beyond the text itself.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <param name="place">The place.</param>
    /// <param name="input">What is typed.</param>
    /// <returns>Null when nothing special happens.</returns>
    public static TypingEdit? Type(LanguageRules rules, TypingPlace place, string input) => StepOver(rules, place, input) ?? Close(rules, place, input) ?? Outdent(rules, place, input);

    /// <summary>
    /// Finds how something typed goes around the selection.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="start">Where the selection begins.</param>
    /// <param name="length">How long it is.</param>
    /// <param name="input">What is typed.</param>
    /// <returns>Null when it replaces the selection as always.</returns>
    public static TypingEdit? Surround(LanguageRules rules, string text, int start, int length, string input)
    {
        if (rules.SurroundingPairs.FirstOrDefault(pair => pair.Open == input) is not { } found)
        {
            return null;
        }

        var surrounded = string.Concat(found.Open, text.AsSpan(start, length), found.Close);

        return new TypingEdit(start, length, surrounded, start + surrounded.Length);
    }

    /// <summary>
    /// Finds what Backspace removes between a pair with nothing in it.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <param name="place">The place.</param>
    /// <returns>Null when it removes one character as always.</returns>
    public static TypingEdit? Backspace(LanguageRules rules, TypingPlace place)
    {
        var pair = rules.ClosingPairs.FirstOrDefault(pair => pair.Open.Length == 1 && EndsWith(place.Before, pair.Open) && StartsWith(place.After, pair.Close));

        return pair is null ? null : new TypingEdit(place.Caret - 1, 1 + pair.Close.Length, "", place.Caret - 1);
    }

    // What is there already is as good as typed.
    private static TypingEdit? StepOver(LanguageRules rules, TypingPlace place, string input)
    {
        var isThere = input.Length == 1 && StartsWith(place.After, input) && rules.ClosingPairs.Any(pair => pair.Close == input);

        return isThere && !IsEscaped(place) ? new TypingEdit(place.Caret, 0, "", place.Caret + 1) : null;
    }

    private static TypingEdit? Close(LanguageRules rules, TypingPlace place, string input)
    {
        if (!IsFree(rules, place.After))
        {
            return null;
        }

        var typed = place.Before + input;
        var pair = rules.ClosingPairs.FirstOrDefault(pair => EndsWith(typed, pair.Open) && !(place.Within is not null && pair.NotIn.Contains(place.Within)));
        if (pair is null || (pair.Open == pair.Close && IsPartOfWord(typed[..^pair.Open.Length])))
        {
            return null;
        }

        return new TypingEdit(place.Caret, 0, input + pair.Close, place.Caret + input.Length);
    }

    // A line that ends a block begins where the block began as soon as it can be seen that it does.
    private static TypingEdit? Outdent(LanguageRules rules, TypingPlace place, string input)
    {
        var margin = place.Margin;
        if (rules.DecreaseIndent is not { } ends || margin.Length == 0 || ends.Fits(place.Before + place.After) || !ends.Fits(place.Before + input + place.After))
        {
            return null;
        }

        var start = place.LineStart;
        var text = margin.Shorten(place.Indent) + place.Before[margin.Length..] + input;

        return margin.Length > MarginOf(place.Previous) ? null : new TypingEdit(start, place.Before.Length, text, start + text.Length);
    }

    private static int MarginOf(string line) => line.Length - line.TrimStart(' ', '\t').Length;

    private static bool IsFree(LanguageRules rules, string after) => after.Length == 0 || char.IsWhiteSpace(after[0]) || rules.CloseBefore.Contains(after[0], StringComparison.Ordinal);

    // A quote after a letter is an apostrophe, and after another quote it ends a text.
    private static bool IsPartOfWord(string before) => before is [.., var last] && (char.IsLetterOrDigit(last) || last is '_' or '"' or '\'' or '`');

    private static bool IsEscaped(TypingPlace place) => (place.Before.Length - place.Before.TrimEnd('\\').Length) % 2 == 1;

    private static bool EndsWith(string text, string end) => text.EndsWith(end, StringComparison.Ordinal);

    private static bool StartsWith(string text, string start) => text.StartsWith(start, StringComparison.Ordinal);
}
