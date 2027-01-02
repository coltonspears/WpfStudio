using WpfStudio.Extensions.Grammars.Patterns;

namespace WpfStudio.Extensions.Tests.Grammars;

/// <summary>
/// Patterns that are written for another library.
/// </summary>
public sealed class PatternTests
{
    [Theory]
    [InlineData(@"\h+", "xyz 1aF", "1aF")]
    [InlineData(@"\H+", "12 xyz", " xyz")]
    [InlineData(@"[\h_]+", "xyz 1a_F", "1a_F")]
    [InlineData(@"\x{41}\x{1F600}", "A\U0001F600", "A\U0001F600")]
    [InlineData(@"a++b", "aaab", "aaab")]
    [InlineData(@"(?:a|ab)?+c", "abc", "c")]
    [InlineData(@"a{,2}b", "aaab", "aab")]
    [InlineData(@"a{2}+b", "aaaab", "aaaab")]
    [InlineData(@"x{y}", "x{y}", "x{y}")]
    [InlineData(@"[[:alpha:]_][[:alnum:]_]*", "1 b2_", "b2_")]
    [InlineData(@"[[:^space:]]+", "  ab ", "ab")]
    [InlineData(@"\p{Alpha}+", "1é", "é")]
    [InlineData(@"\p{^Alpha}", "é1", "1")]
    [InlineData(@"\P{Lu}", "AAb", "b")]
    [InlineData(@"[a-z&&[^aeiou]]+", "aeixyz", "xyz")]
    [InlineData(@"[^a-z&&[^aeiou]]+", "xyzaei1", "aei1")]
    [InlineData(@"[a[bc]]+", "xabc", "abc")]
    [InlineData(@"[^a[bc]]+", "abcx", "x")]
    [InlineData(@"[]a]+", "x]a", "]a")]
    [InlineData(@"[\w-]+", ". a-b", "a-b")]
    [InlineData(@"[a\-z]+", "b-", "-")]
    [InlineData(@"[\x{1F600}-\x{1F64F}]", "a\U0001F601", "\U0001F601")]
    [InlineData(@"(?<q>['""])(?<t>.*?)\k<q>", "a 'b\"' c", "'b\"'")]
    [InlineData(@"(a)(?<n>b)\1\k<n>", "abab", "abab")]
    [InlineData(@"(?<p>\((?:[^()]|\g<p>)*\))", "f(a(b)c)", "(a(b)c)")]
    [InlineData(@"(?x) a b # words (
                  c", "abc", "abc")]
    [InlineData(@"(?x: a \  b)c d", "a bc d", "a bc d")]
    [InlineData("(?x) a # one (\n (b) # two [\n c", "abc", "abc")]
    [InlineData(@"(?<=x)a|b\Kc", "bc", "c")]
    [InlineData(@"/\*(?~\*/)\*/", "a /* b */ */", "/* b */")]
    [InlineData(@"[\x{61 62}]+\x{63 64}", "xabcd", "abcd")]
    [InlineData(@"a{2,0}b", "aaab", "aab")]
    [InlineData(@"(?<q>')?a(?(<q>)'|;)", "a' 'a'", "'a'")]
    [InlineData(@"(?i)ABC", "abc", "abc")]
    [InlineData(@"(?i:A)bc", "abC abc", "abc")]
    [InlineData(@"(?<=a|bc)d", "bcd", "d")]
    [InlineData(@"a(?#remark)b", "ab", "ab")]
    [InlineData(@"\R", "a\r\n", "\r\n")]
    [InlineData(@"a#b c", "a#b c", "a#b c")]
    public void MeansTheSame(string pattern, string text, string found)
    {
        var used = new Pattern(pattern);

        var match = used.Find(text, 0, default);

        Assert.Null(used.Fault);
        Assert.Equal(found, match?.Value);
    }

    [Theory]
    [InlineData(@"\Ga", 1, true, 1)]
    [InlineData(@"\Ga", 1, false, null)]
    [InlineData(@"\Ga", 0, true, null)]
    [InlineData(@"\Ga|b", 0, true, 0)]
    public void Anchors(string pattern, int from, bool isAnchored, int? index) =>
        Assert.Equal(index, new Pattern(pattern).Find("ba", from, new PatternPlace(false, isAnchored))?.Index);

    [Fact]
    public void StartOfTheFile()
    {
        var pattern = new Pattern(@"\A#!");

        Assert.NotNull(pattern.Find("#!", 0, new PatternPlace(true, false)));
        Assert.Null(pattern.Find("#!", 0, new PatternPlace(false, false)));
    }

    [Theory]
    [InlineData("(a")]
    [InlineData("[a")]
    [InlineData(@"(?@a)")]
    [InlineData(@"\p{Nobody}")]
    public void WhatCannotBeUsedFindsNothing(string pattern)
    {
        var used = new Pattern(pattern);

        Assert.Null(used.Find("a", 0, default));
        Assert.NotNull(used.Fault);
    }

    [Fact]
    public void GroupsKeepTheirNumbers()
    {
        var match = new Pattern("(a)(?<n>b)(c)").Find("abc", 0, default);

        Assert.Equal(["abc", "a", "b", "c"], match?.Groups.Values.Select(group => group.Value));
        Assert.Equal("c", match?.Groups[3].Value);
    }
}
