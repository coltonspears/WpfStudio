using System.Text;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Tests.Typing.Oracles;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests.Typing;

/// <summary>
/// The typing-path changes give the answers the code they replaced gave. Each compares the new code with the old,
/// kept in <c>Oracles</c>, over texts and edits drawn from a fixed seed, so a failure reproduces.
/// </summary>
public sealed class TypingPathEquivalenceTests
{
    private const int Seed = 20261217;

    private static readonly string[] CSharpPieces =
    [
        "using System;\n", "/// <summary>Does it.</summary>\n", "/// <param name=\"x\">The <c>x</c>.</param>\n", "// note { \" '\n",
        "/* block\n { */\n", "namespace N\n{\n", "public class C\n{\n", "    void M(int a, string b)\n    {\n", "        if (a > 0)\n",
        "            Run(a);\n", "        else\n        {\n", "        }\n", "    }\n", "}\n", "        var s = \"a { b\";\n",
        "        var v = @\"x \"\" { y\";\n", "        var i = $\"{a} and {{b}}\";\n", "        var r = \"\"\"\n raw { \n \"\"\";\n",
        "        char c = '{', d = '\\'';\n", "        switch (a)\n        {\n            case 1:\n                break;\n            default:\n                return;\n        }\n",
        "        var t = a > 1 ? b : \"\";\n", "        Call(x: 1, y: (2));\n", "        list[i] = (a + b);\n", "#region Things\n", "#endregion\n",
        "#if DEBUG\n", "#endif\n", "        Items.Where(x => x.Ok)\n            .Select(x => x);\n", "    public int P { get; set; }\n", "\r\n", "\n",
        "    public C() : base()\n    {\n    }\n",
    ];

    private static readonly string[] XamlPieces =
    [
        "<Grid>", "</Grid>", "<StackPanel Margin=\"4\">", "</StackPanel>", "<TextBlock Text=\"{Binding Name}\"/>", "<Button Content='Go' />",
        "<!-- note <Grid> -->", "<![CDATA[ <x> ]]>", "<?pi data?>", "<x:Array Type=\"x:String\">", "</x:Array>", "<Border xml:space=\"preserve\">",
        "</Border>", "<Label Content=\"a &amp; b\"/>", "\n", "\r\n", "    ", "text", "<Grid.Row>", "</Grid.Row>", "<Bad:Name:Here>", "<1Bad>",
        "<Run Text=\"{Binding Path=A, Converter={StaticResource C}}\"/>", "<TextBox Text=\"&quot;{\"/>",
    ];

    private static string Compose(Random random, string[] pieces, int count)
    {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++) text.Append(pieces[random.Next(pieces.Length)]);
        return text.ToString();
    }

    /// <summary>A random edit: a few characters removed, a piece or a character inserted, as typing and pasting make.</summary>
    private static string Edit(Random random, string text, string[] pieces)
    {
        int at = random.Next(text.Length + 1), removed = random.Next(4) == 0 ? Math.Min(random.Next(1, 6), text.Length - at) : 0;
        string inserted = random.Next(3) switch { 0 => pieces[random.Next(pieces.Length)], 1 => "", _ => ((char)random.Next(32, 127)).ToString() };
        return text.Remove(at, removed).Insert(at, inserted);
    }

    [Fact]
    public void CommonSuffixMatchesComparingOneCharacterAtATime()
    {
        var random = new Random(Seed);
        for (int round = 0; round < 2_000; round++)
        {
            // Lengths around the comparison's block size, with the difference anywhere, or none.
            int shared = random.Next(0, 700), first = random.Next(0, 300), second = random.Next(0, 300);
            string common = new(Enumerable.Range(0, shared).Select(_ => (char)random.Next('a', 'd')).ToArray());
            string a = new string(Enumerable.Range(0, first).Select(_ => (char)random.Next('a', 'd')).ToArray()) + common;
            string b = new string(Enumerable.Range(0, second).Select(_ => (char)random.Next('a', 'd')).ToArray()) + common;
            Assert.Equal(OriginalTextHelpers.CommonSuffixLength(a, b), TextComparison.CommonSuffixLength(a, b));
            Assert.Equal(OriginalTextHelpers.CommonSuffixLength(a, a), TextComparison.CommonSuffixLength(a, a));
        }
        Assert.Equal(0, TextComparison.CommonSuffixLength("", "abc"));
    }

    [Fact]
    public void ChangesBetweenTextsMatchTheOriginal()
    {
        var random = new Random(Seed);
        var text = Compose(random, CSharpPieces, 60);
        for (int round = 0; round < 3_000; round++)
        {
            var next = Edit(random, text, CSharpPieces);
            Assert.Equal(OriginalTextHelpers.Between(text, next), TextChange.Between(text, next));
            text = next;
        }
    }

    [Fact]
    public void LineTextsMatchTheOriginal()
    {
        var random = new Random(Seed);
        for (int round = 0; round < 300; round++)
        {
            var text = Compose(random, CSharpPieces, random.Next(0, 40));
            int lines = LineTarget.CountLines(text);
            for (int line = 0; line <= lines + 2; line++) Assert.Equal(OriginalTextHelpers.LineText(text, line), LineAnchors.LineText(text, line));
        }
        // Longer texts, which are skipped through in blocks, ending with and without a line break.
        foreach (var text in new[] { TypingWorkload.BuildCSharp(3_000), TypingWorkload.BuildCSharp(3_000).TrimEnd(), TypingWorkload.BuildXaml(1_000).Replace("\r\n", "\n") })
        {
            int lines = LineTarget.CountLines(text);
            for (int line = 0; line <= lines + 2; line++) Assert.Equal(OriginalTextHelpers.LineText(text, line), LineAnchors.LineText(text, line));
        }
    }

    [Fact]
    public void InlineHintsMoveAsTheyDid()
    {
        var random = new Random(Seed);
        for (int round = 0; round < 200; round++)
        {
            var hints = Enumerable.Range(0, random.Next(0, 60)).Select(i => new InlayHint(random.Next(0, 400), "h" + i, i % 2 == 0 ? "Type" : "Parameter")).ToArray();
            var original = new OriginalInlayHints(); original.Set(hints);
            var points = new ShiftingPoints<InlayHint>(); points.Set(hints.Select(hint => (hint.Position, hint)));
            for (int edit = 0; edit < 40; edit++)
            {
                int offset = random.Next(0, 420), removed = random.Next(3) == 0 ? random.Next(1, 30) : 0, inserted = random.Next(3) == 0 ? 0 : random.Next(1, 20);
                original.Shift(offset, removed, inserted); points.Shift(offset, removed, inserted);
                Assert.Equal(original.Hints, Enumerable.Range(0, points.Count).Select(index => points[index].Value with { Position = points[index].Position }));
                int probe = random.Next(0, 450);
                Assert.Equal(original.Hints.Count(hint => hint.Position < probe), points.FirstAtOrAfter(probe));
            }
        }
    }

    [Fact]
    public void CSharpFoldingMatchesTheOriginal()
    {
        var random = new Random(Seed);
        for (int round = 0; round < 300; round++)
        {
            var text = Compose(random, CSharpPieces, random.Next(0, 80));
            for (int edit = 0; edit < 5; edit++, text = Edit(random, text, CSharpPieces))
                Assert.Equal(OriginalCSharpFolding.Find(text), CSharpFolding.Find(text));
        }
    }

    [Fact]
    public void CSharpTypingPlansMatchTheOriginal()
    {
        var random = new Random(Seed);
        string[] inputs = ["(", ")", "{", "}", "[", "]", "\"", "'", "\n", "\r\n", "a"];
        for (int round = 0; round < 150; round++)
        {
            var text = Compose(random, CSharpPieces, random.Next(1, 50));
            for (int edit = 0; edit < 3; edit++, text = Edit(random, text, CSharpPieces))
            for (int probe = 0; probe < 25; probe++)
            {
                int caret = random.Next(text.Length + 1), length = random.Next(0, Math.Min(10, text.Length - caret) + 1);
                foreach (var input in inputs)
                {
                    var original = OriginalCSharpTyping.GetEdit(text, caret, 0, input, closePairs: probe % 4 != 0);
                    var plan = CSharpTypingService.GetEdit(text, caret, 0, input, closePairs: probe % 4 != 0);
                    // Enter in the middle of a string was left to the editor and splits the string since; CSharpTypingTests covers that.
                    bool splitsString = original is null && input is "\n" or "\r\n" && plan?.Edit is { Length: 0, NewText: var added } && added.StartsWith("\" +", StringComparison.Ordinal);
                    if (!splitsString) Assert.Equal(original, plan);
                    if (length > 0) Assert.Equal(OriginalCSharpTyping.Surround(text, caret, length, input), CSharpTypingService.Surround(text, caret, length, input));
                }
                Assert.Equal(OriginalCSharpTyping.Backspace(text, caret), CSharpTypingService.Backspace(text, caret));
                Assert.Equal(OriginalCSharpTyping.OpenBraces(text, caret), CSharpTypingService.OpenBraces(text, caret));
            }
        }
    }

    [Fact]
    public void XamlTypingPlansMatchTheOriginal()
    {
        var random = new Random(Seed);
        string[] inputs = [">", "/", "\"", "'", "\n", "\r\n", "a"];
        for (int round = 0; round < 200; round++)
        {
            var text = Compose(random, XamlPieces, random.Next(1, 40));
            for (int edit = 0; edit < 3; edit++, text = Edit(random, text, XamlPieces))
            for (int probe = 0; probe < 30; probe++)
            {
                int caret = random.Next(text.Length + 1);
                foreach (var input in inputs)
                    Assert.Equal(OriginalXamlTyping.GetEdit(text, caret, 0, input), XamlTypingService.GetEdit(text, caret, 0, input));
            }
        }
    }

    [Fact]
    public void XamlTypingPlansMatchTheOriginalWhereTagsAreTyped()
    {
        // '>' is the costly case: a tag typed into a well-formed file, where the text without it is read on from the caret,
        // and into an ill-formed one, where the text with it is read as well. Nested tags of the same name are common in both.
        var random = new Random(Seed);
        var outcomes = new Dictionary<(bool Reread, bool Closed), int>();
        for (int round = 0; round < 800; round++)
        {
            string text;
            int at;
            if (round % 2 == 0)
            {
                text = TypingWorkload.BuildXaml(random.Next(8, 60));
                var lineStarts = LineAnchors.LineStarts(text, int.MaxValue);
                at = lineStarts[random.Next(1, lineStarts.Count - 1)];
            }
            else
            {
                text = Compose(random, XamlPieces, random.Next(0, 30));
                at = random.Next(text.Length + 1);
            }
            string name = random.Next(4) switch { 0 => "Grid", 1 => "StackPanel", 2 => "x:Array", _ => "Border" };
            string tag = "<" + name + (random.Next(2) == 0 ? "" : " Margin=\"1\"") + (random.Next(3) == 0 ? " " : "");
            // Sometimes its closing tag is already there, so that only the text with the tag is well formed.
            if (round % 3 == 0) text = text.Insert(at, "</" + name + ">\n");
            text = text.Insert(at, tag);
            int caret = at + tag.Length;
            var expected = OriginalXamlTyping.GetEdit(text, caret, 0, ">");
            XamlTypingService.ScannedCharacters = 0;
            Assert.Equal(expected, XamlTypingService.GetEdit(text, caret, 0, ">"));
            // Reading the text with the tag as well scans the whole text a second time.
            var outcome = (XamlTypingService.ScannedCharacters > text.Length, expected is not null);
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
        // Every way through was compared: answered from the text without the tag, either way, and from both readings. Both
        // readings never close the tag: when the text with it is well formed and leaves it open, so is the text without it.
        Assert.True(outcomes.GetValueOrDefault((false, true)) > 50, string.Join(", ", outcomes));
        Assert.True(outcomes.GetValueOrDefault((false, false)) > 50, string.Join(", ", outcomes));
        Assert.True(outcomes.GetValueOrDefault((true, false)) > 50, string.Join(", ", outcomes));
    }

    [Fact]
    public void XamlNamesAreCheckedAsTheXmlRulesCheckedThem()
    {
        // Every character as the first and as a later character of an element's name, and every surrogate pair after one.
        for (int c = 0; c <= char.MaxValue; c++)
        {
            string character = ((char)c).ToString();
            foreach (var text in new[] { "<" + character + "x", "<x" + character, "<p:" + character, "<Grid " + character + "a=\"1\"" })
                Assert.Equal(OriginalXamlTyping.GetEdit(text, text.Length, 0, ">"), XamlTypingService.GetEdit(text, text.Length, 0, ">"));
        }
        for (int high = 0xD800; high <= 0xDBFF; high += 0x3F)
        for (int low = 0xDC00; low <= 0xDFFF; low += 0x3F)
        {
            string text = "<x" + (char)high + (char)low;
            Assert.Equal(OriginalXamlTyping.GetEdit(text, text.Length, 0, ">"), XamlTypingService.GetEdit(text, text.Length, 0, ">"));
        }
    }
}
