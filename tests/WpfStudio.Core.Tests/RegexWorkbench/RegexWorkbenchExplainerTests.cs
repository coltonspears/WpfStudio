using System.Text.RegularExpressions;
using WpfStudio.Core.Text.RegexWorkbench;

namespace WpfStudio.Core.Tests.RegexWorkbench;

/// <summary>The explainer on every construct of .NET regular expression syntax, and on what it must not guess at.</summary>
public sealed class RegexWorkbenchExplainerTests
{
    private static string[] Lines(string pattern, RegexOptions options = RegexOptions.None) =>
        RegexWorkbenchExplainer.Lines(pattern, options).Select(line => new string(' ', line.Depth * 2) + line.Text).ToArray();

    [Theory]
    // Literals and the dot
    [InlineData("abc", "the text `abc`")]
    [InlineData("a", "the character `a`")]
    [InlineData(" ", "a space")]
    [InlineData(@"\.", "the character `.`")]
    [InlineData(@"a\.b", "the text `a.b`")]
    [InlineData(".", "any character except a line feed (\\n)")]
    // Anchors
    [InlineData("^", "the start of the text")]
    [InlineData("$", "the end of the text, or just before a \\n that ends it")]
    [InlineData(@"\A", "the start of the text")]
    [InlineData(@"\Z", "the end of the text, or just before a \\n that ends it")]
    [InlineData(@"\z", "the very end of the text")]
    [InlineData(@"\G", "the place where the previous match ended")]
    [InlineData(@"\b", "a word boundary (between a word character and something else)")]
    [InlineData(@"\B", "a position that is not a word boundary")]
    // Class escapes and Unicode categories
    [InlineData(@"\d", "a digit")]
    [InlineData(@"\D", "any character except a digit")]
    [InlineData(@"\w", "a word character (a letter, a digit or _)")]
    [InlineData(@"\W", "any character except a word character")]
    [InlineData(@"\s", "a whitespace character")]
    [InlineData(@"\S", "any character except whitespace")]
    [InlineData(@"\p{Lu}", "a character in the Unicode category Lu (uppercase letters)")]
    [InlineData(@"\P{IsGreek}", "any character not in the Unicode block Greek")]
    // Character escapes
    [InlineData(@"\t", "a tab (\\t)")]
    [InlineData(@"\n", "a line feed (\\n)")]
    [InlineData(@"\r", "a carriage return (\\r)")]
    [InlineData(@"\e", "an escape character (\\e)")]
    [InlineData(@"\x41", "the character `A`")]
    [InlineData(@"\u00e9", "the character `é`")]
    [InlineData(@"\x01", "the character (U+0001)")]
    [InlineData(@"\cC", "the control character Ctrl+C (U+0003)")]
    [InlineData(@"\012", "the character U+000A (octal \\012)")]
    // Character classes
    [InlineData("[abc]", "one of: `a`, `b` or `c`")]
    [InlineData("[a-zA-Z0-9_]", "one of: a lowercase letter a–z, an uppercase letter A–Z, a digit 0–9 or `_`")]
    [InlineData("[^0-9]", "any character except a digit 0–9")]
    [InlineData("[.]", "the character `.`")]
    [InlineData(@"[\d.-]", "one of: a digit, `.` or `-`")]
    [InlineData("[]a]", "one of: `]` or `a`")]
    [InlineData("[a-z-[aeiou]]", "one of: a lowercase letter a–z, but not one of: `a`, `e`, `i`, `o` or `u`")]
    [InlineData(@"[^\s""]", "any character except whitespace or `\"`")]
    [InlineData(@"[\b]", "a backspace (\\b)")]
    [InlineData("[x-z]", "a character from `x` to `z`")]
    // Quantifiers, greedy and lazy
    [InlineData(@"\d+", "one or more of: a digit")]
    [InlineData(@"\d*", "zero or more of: a digit")]
    [InlineData(@"\d?", "optionally: a digit")]
    [InlineData(@"\d{4}", "exactly 4 of: a digit")]
    [InlineData(@"\d{2,}", "2 or more of: a digit")]
    [InlineData(@"\d{2,5}", "between 2 and 5 of: a digit")]
    [InlineData(@"\d{0,1}", "optionally: a digit")]
    [InlineData(@"\w+?", "one or more of: a word character (a letter, a digit or _), lazily (as few as possible)")]
    [InlineData(".*?", "zero or more of: any character except a line feed (\\n), lazily (as few as possible)")]
    [InlineData("a{2,3}?", "between 2 and 3 of: the character `a`, lazily (as few as possible)")]
    [InlineData("a{x", "the text `a{x`")]
    // Groups of every kind
    [InlineData(@"(\d)", "group 1, captured: a digit")]
    [InlineData(@"(?<year>\d{4})", "a group named `year`: exactly 4 of: a digit")]
    [InlineData(@"(?'year'\d{4})", "a group named `year`: exactly 4 of: a digit")]
    [InlineData("(?:ab)", "a group (not captured): the text `ab`")]
    [InlineData("(?=x)", "followed by (look-ahead, not part of the match): the character `x`")]
    [InlineData("(?!x)", "not followed by (negative look-ahead): the character `x`")]
    [InlineData(@"(?<=\$)", "preceded by (look-behind, not part of the match): the character `$`")]
    [InlineData("(?<!0)", "not preceded by (negative look-behind): the character `0`")]
    [InlineData("(?>a+)", "an atomic group (once it has matched, it is never tried again another way): one or more of: the character `a`")]
    [InlineData("()", "group 1, captured: nothing (an empty match)")]
    // Balancing groups
    [InlineData(@"(?<o>\()(?<c-o>\))", "a balancing group: drops the last capture of `o` and captures as `c` the text between that capture and here: the character `)`")]
    [InlineData("(?<o>a)(?<-o>b)", "a balancing group: drops the last capture of `o` (fails when it has none): the character `b`")]
    [InlineData("(?<o>a)(?'-o'b)", "a balancing group: drops the last capture of `o` (fails when it has none): the character `b`")]
    // Backreferences
    [InlineData(@"(a)\1", "the same text that group 1 last captured (a backreference)")]
    [InlineData(@"(?<q>')\k<q>", "the same text that the group named `q` last captured (a backreference)")]
    [InlineData(@"(?<q>')\k'q'", "the same text that the group named `q` last captured (a backreference)")]
    // Inline options and comments
    [InlineData("(?i)a", "from here to the end of the enclosing group: case is ignored")]
    [InlineData("(?-i:A)", "a group (not captured) where case matters: the character `A`")]
    [InlineData("(?sm-x)", "from here to the end of the enclosing group: the dot matches \\n too, ^ and $ match at line breaks and whitespace in the pattern counts")]
    [InlineData("(?#year first)", "a comment: year first")]
    public void EachConstructIsSaidInPlainWords(string pattern, string expected)
    {
        Assert.Null(RegexWorkbenchEvaluator.Validate(pattern, RegexOptions.None));
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.Contains(expected, lines.Select(line => line.Text));
        Assert.All(lines, line => Assert.True(line.IsExplained, line.Text));
    }

    [Fact]
    public void ADatePatternReadsAsAnIndentedTree()
    {
        Assert.Equal(
        [
            "the start of the text",
            "a group named `year`: exactly 4 of: a digit",
            "the character `-`",
            "a group named `month`:",
            "  one of: `0` or `1`",
            "  a digit",
            "the end of the text, or just before a \\n that ends it",
        ], Lines(@"^(?<year>\d{4})-(?<month>[01]\d)$"));
    }

    [Fact]
    public void AlternativesAreListedInOrderWithAnEmptyOneNamed()
    {
        Assert.Equal(
        [
            "one of 3 alternatives, tried in order:",
            "  either: the text `cat`",
            "  or: the text `dog`",
            "  or: nothing (an empty match)",
        ], Lines("cat|dog|"));
    }

    [Fact]
    public void AQuantifiedGroupHoldsItsAlternatives()
    {
        Assert.Equal(
        [
            "one or more of:",
            "  group 1, captured:",
            "    one of 2 alternatives, tried in order:",
            "      either: the character `a`",
            "      or: the character `b`",
        ], Lines("(a|b)+"));
    }

    [Fact]
    public void ConditionalsOnAGroupANameOrALookAhead()
    {
        Assert.Equal(["a conditional: if group 1 has captured something", "  then: the text `yes`", "  otherwise: the text `no`"],
            Lines("(a)?(?(1)yes|no)").Skip(1));
        Assert.Equal(["a conditional: if the group named `n` has captured something", "  then: the character `y`", "  otherwise: nothing (an empty match)"],
            Lines("(?<n>a)?(?(n)y)").Skip(1));
        Assert.Equal(
        [
            "a conditional: if the text here matches the test",
            "  the test: followed by (look-ahead, not part of the match): the character `a`",
            "  then: the text `ab`",
            "  otherwise: the text `cd`",
        ], Lines("(?(?=a)ab|cd)"));
        // A name that is not a group is an expression to test, as the engine reads it.
        Assert.Equal("  the test: followed by (look-ahead, not part of the match): the text `abc`", Lines("(?(abc)x|y)")[1]);
    }

    [Fact]
    public void ExplicitCaptureAndInlineNMakePlainGroupsNonCapturing()
    {
        Assert.Equal("a group (not captured, because of ExplicitCapture): the character `a`", Lines("(a)", RegexOptions.ExplicitCapture)[0]);
        Assert.Equal("a group (not captured, because of ExplicitCapture): the character `a`", Lines("(?n)(a)")[1]);
        // Numbering continues past non-capturing groups.
        Assert.Equal(["a group (not captured): the character `a`", "group 1, captured: the character `b`"], Lines("(?:a)(b)"));
    }

    [Fact]
    public void IgnorePatternWhitespaceSkipsSpacesAndListsComments()
    {
        Assert.Equal(["the text `ab`", "a comment: the year", "one or more of: the character `c`"],
            Lines("a b # the year\n c +", RegexOptions.IgnorePatternWhitespace));
        Assert.Equal(["the text `ab`", "a comment: the year", "one or more of: the character `c`"], Lines("(?x)a b # the year\n c +").Skip(1));
        // Without the option a space is a character.
        Assert.Equal(["the text `a b`"], Lines("a b"));
    }

    [Fact]
    public void OptionsChangeWhatTheDotAndAnchorsMean()
    {
        Assert.Equal(["the start of a line", "any character", "the end of a line (before a \\n, or at the end of the text)"],
            Lines("^.$", RegexOptions.Multiline | RegexOptions.Singleline));
        // A scoped option ends with its group.
        Assert.Equal(["a group (not captured) where the dot matches \\n too: any character", "any character except a line feed (\\n)"], Lines("(?s:.)."));
    }

    [Fact]
    public void PartsKnowWhereTheyAreInThePattern()
    {
        const string pattern = @"(?<year>\d{4})-\w+";
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.Equal(@"(?<year>\d{4})", pattern.Substring(lines[0].Start, lines[0].Length));
        Assert.Equal("-", pattern.Substring(lines[1].Start, lines[1].Length));
        Assert.Equal(@"\w+", pattern.Substring(lines[2].Start, lines[2].Length));
    }

    [Theory]
    [InlineData(@"\q", @"not explained: `\q`")]
    [InlineData("a)b", "not explained: `)`")]
    [InlineData(@"\12", @"not explained: `\12`")]
    [InlineData("(?<a b>x)", "not explained: `(?<a b>x)`")]
    [InlineData("(?z)", "not explained: `(?z)`")]
    [InlineData("[abc", "not explained: `[abc`")]
    [InlineData("**", "not explained: `*` (a quantifier with nothing before it to repeat)")]
    public void WhatIsNotUnderstoodIsShownAsItIsAndNeverGuessed(string pattern, string expected)
    {
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.Contains(lines, line => !line.IsExplained && line.Text == expected);
    }

    [Fact]
    public void AnUnclosedGroupIsMarkedButItsPartsAreStillExplained()
    {
        var lines = RegexWorkbenchExplainer.Lines("(abc");
        Assert.False(lines[0].IsExplained);
        Assert.Equal("group 1, captured (never closed)", lines[0].Text);
        Assert.Equal("the text `abc`", lines[1].Text);
    }

    [Fact]
    public void DeeplyNestedGroupsStopBeforeTheStackRunsOut()
    {
        var pattern = new string('(', 5000) + "a" + new string(')', 5000);
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.Contains(lines, line => !line.IsExplained);
        Assert.True(lines.Count < 200);
    }

    [Fact]
    public void EveryPatternOfARealisticSetIsFullyExplained()
    {
        string[] patterns =
        [
            @"^[\w.+-]+@[\w-]+\.[\w.-]+$",
            @"^(?:\+?1[-. ]?)?\(?(\d{3})\)?[-. ]?(\d{3})[-. ]?(\d{4})$",
            @"(?<=\bclass\s)\w+",
            @"^\s*(?<key>[^=#]+?)\s*=\s*(?<value>.*)$",
            @"\b(\w+)\s+\1\b",
            @"^(?>[^()]+|(?<open>\()|(?<-open>\)))*(?(open)(?!))$",
            @"(?i)\b(?:https?|ftp)://[^\s/$.?#].[^\s]*",
            @"^#?([a-f0-9]{6}|[a-f0-9]{3})$",
            @"[\p{L}\p{Mn}]+",
            @"\d{1,3}(?:,\d{3})*(?:\.\d+)?",
        ];
        foreach (var pattern in patterns)
        {
            Assert.Null(RegexWorkbenchEvaluator.Validate(pattern, RegexOptions.None));
            Assert.All(RegexWorkbenchExplainer.Lines(pattern), line => Assert.True(line.IsExplained, $"{pattern}: {line.Text}"));
        }
    }

    [Theory]
    [InlineData(@"a\123456789012", "not explained: `\\123456789012`")]
    [InlineData(@"a\99999999999999999999", "not explained: `\\99999999999999999999`")]
    public void ABackreferenceNumberTooLargeForAnIntIsNotExplainedRatherThanThrown(string pattern, string expected)
    {
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.Equal(2, lines.Count);
        Assert.Equal("the character `a`", lines[0].Text);
        Assert.Equal(expected, lines[1].Text);
        Assert.False(lines[1].IsExplained);
        // The engine's message is what the workbench shows for it.
        Assert.NotNull(RegexWorkbenchEvaluator.Evaluate(new(pattern, RegexOptions.None, "a", TimeSpan.FromSeconds(1)), CancellationToken.None).Error);
    }

    [Theory]
    [InlineData("a{123456789012}")]
    [InlineData("a{1,99999999999999999999}")]
    [InlineData("(?<123456789012>a)")]
    [InlineData(@"(a)\k<123456789012>")]
    [InlineData("(?(123456789012)a|b)")]
    [InlineData(@"\x4")]
    [InlineData(@"\u12")]
    [InlineData(@"[\777]")]
    public void OversizedOrShortNumbersInThePatternDoNotThrow(string pattern)
    {
        var lines = RegexWorkbenchExplainer.Lines(pattern);
        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, line => line.Text.Contains("could not read it", StringComparison.Ordinal));
    }
}
