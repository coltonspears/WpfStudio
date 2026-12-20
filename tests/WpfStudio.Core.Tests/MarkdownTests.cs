using System.Diagnostics;
using WpfStudio.Core.Markdown;

namespace WpfStudio.Core.Tests;

/// <summary>The preview's Markdown parser. Documents are compared as a short outline, so a test reads like the Markdown it is about.</summary>
public sealed class MarkdownTests
{
    [Theory]
    [InlineData("# One", "h1(One)")]
    [InlineData("###### Six ##", "h6(Six)")]
    [InlineData("# C#", "h1(C#)")]
    [InlineData("#hashtag", "p(#hashtag)")]
    [InlineData("####### seven", "p(####### seven)")]
    [InlineData("Title\n=====", "h1(Title)")]
    [InlineData("Two\nlines\n---\ntext", "h2(Two lines) p(text)")]
    [InlineData("- item\n---", "ul(li(p(item))) hr")]
    [InlineData("---", "hr")]
    [InlineData("* * *", "hr")]
    [InlineData("one\ntwo\n\nthree", "p(one two) p(three)")]
    [InlineData("one  \ntwo", "p(one<br>two)")]
    [InlineData("one\\\ntwo", "p(one<br>two)")]
    [InlineData("a\r\nb\r\n\r\nc", "p(a b) p(c)")]
    [InlineData("", "")]
    [InlineData("\n\n  \n", "")]
    public void HeadingsRulesAndParagraphs(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("```cs\nvar a = 1;\n\n  b\n```\nafter", "code[cs](var a = 1;|| b) p(after)")]
    [InlineData("~~~\n```\n~~~", "code[](```)")]
    [InlineData("````\n```\n````", "code[](```)")]
    [InlineData("```\nnever closed\n# not a heading", "code[](never closed|# not a heading)")]
    [InlineData("```\n```", "code[]()")]
    [InlineData("```\n\n\nx\n```", "code[](||x)")]
    [InlineData("``` C# title=x\na\n```", "code[C#](a)")]
    [InlineData("  ```\n  a\n    b\n  ```", "code[](a|  b)")]
    [InlineData("    a\n\n      b\n\nc", "code[](a||  b) p(c)")]
    [InlineData("\tcode", "code[](code)")]
    [InlineData("text\n    still text", "p(text still text)")]
    [InlineData("```inline``` text", "p(`inline` text)")]
    public void CodeBlocks(string text, string expected) => Assert.Equal(expected.Replace("|| b", "||  b", StringComparison.Ordinal), Outline(text));

    [Theory]
    [InlineData("*a* _b_ **c** __d__ ***e***", "p(<i>a</i> <i>b</i> <b>c</b> <b>d</b> <i><b>e</b></i>)")]
    [InlineData("**bold *and italic* text**", "p(<b>bold <i>and italic</i> text</b>)")]
    [InlineData("snake_case_name and 2 * 3 * 4", "p(snake_case_name and 2 * 3 * 4)")]
    [InlineData("**not closed", "p(**not closed)")]
    [InlineData("*a **b*", "p(*a *<i>b</i>)")]
    [InlineData("~~gone~~ ~5 to ~10", "p(<s>gone</s> ~5 to ~10)")]
    [InlineData("foo*bar*baz", "p(foo<i>bar</i>baz)")]
    [InlineData("`a*b*` ``c`d``", "p(`a*b*` `c`d`)")]
    [InlineData("`open", "p(`open)")]
    [InlineData("\\*not\\* \\\\ C:\\temp", "p(*not* \\ C:\\temp)")]
    [InlineData("&copy; &amp; &#65; &nothing; AT&T", "p(© & A &nothing; AT&T)")]
    public void EmphasisCodeAndEscapes(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("[a](b.md)", "p(<a b.md>a</a>)")]
    [InlineData("[a](b.md \"Title\")", "p(<a b.md 'Title'>a</a>)")]
    [InlineData("[a](<b c.md>)", "p(<a b c.md>a</a>)")]
    [InlineData("[a](b(c).md)", "p(<a b(c).md>a</a>)")]
    [InlineData("[**a** `b`](c)", "p(<a c><b>a</b> `b`</a>)")]
    [InlineData("[a]", "p([a])")]
    [InlineData("[a](not closed", "p([a](not closed)")]
    [InlineData("![alt *text*](pic.png)", "p(<img pic.png 'alt text'>)")]
    [InlineData("[![build](badge.svg)](https://ci)", "p(<a https://ci><img badge.svg 'build'></a>)")]
    [InlineData("[a [b](c) d](e)", "p([a <a c>b</a> d](e))")]
    [InlineData("[x][One] [one] [One][]\n\n[ONE]: there.md 'T'", "p(<a there.md 'T'>x</a> <a there.md 'T'>one</a> <a there.md 'T'>One</a>)")]
    [InlineData("<https://a.b/c> <me@a.b>", "p(<a https://a.b/c>https://a.b/c</a> <a mailto:me@a.b>me@a.b</a>)")]
    [InlineData("See https://a.b/c(d). Or (www.x.y).", "p(See <a https://a.b/c(d)>https://a.b/c(d)</a>. Or (<a https://www.x.y>www.x.y</a>).)")]
    [InlineData("[https://a.b](c)", "p(<a c>https://a.b</a>)")]
    [InlineData("*[a*](b)", "p(*<a b>a*</a>)")]
    public void LinksAndImages(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("- a\n- b", "ul(li(p(a)) li(p(b)))")]
    [InlineData("- a\n\n- b", "ul*(li(p(a)) li(p(b)))")]
    [InlineData("- a\n- b\n\ntext", "ul(li(p(a)) li(p(b))) p(text)")]
    [InlineData("3. a\n4. b", "ol3(li(p(a)) li(p(b)))")]
    [InlineData("- a\n  - b\n    - c\n- d", "ul(li(p(a) ul(li(p(b) ul(li(p(c)))))) li(p(d)))")]
    [InlineData("1. a\n   ```\n   1. x\n   ```\n2. b", "ol1(li(p(a) code[](1. x)) li(p(b)))")]
    [InlineData("- a\n\n  more\n- b", "ul*(li(p(a) p(more)) li(p(b)))")]
    [InlineData("- wrapped\nline", "ul(li(p(wrapped line)))")]
    [InlineData("- a\n* b", "ul(li(p(a))) ul(li(p(b)))")]
    [InlineData("- [ ] open\n- [x] done\n- [link](a)", "ul(li[ ](p(open)) li[x](p(done)) li(p(<a a>link</a>)))")]
    [InlineData("It was in\n1986. Then", "p(It was in 1986. Then)")]
    [InlineData("Text\n- a", "p(Text) ul(li(p(a)))")]
    [InlineData("-not a list", "p(-not a list)")]
    [InlineData("-\n- b", "ul(li() li(p(b)))")]
    public void Lists(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("> a\n> b\n\nc", "quote(p(a b)) p(c)")]
    [InlineData("> a\nwrapped", "quote(p(a wrapped))")]
    [InlineData("> - a\n> - b\n>\n> > deep", "quote(ul(li(p(a)) li(p(b))) quote(p(deep)))")]
    [InlineData("> [!WARNING]\n> Careful", "quote[warning](p(Careful))")]
    [InlineData("> ```\n> a\n> ```\nb", "quote(code[](a)) p(b)")]
    public void Quotes(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("| a | b |\n|---|:-:|\n| 1 | 2 |\n| 3 |\n\nx", "table[None,Center](a;b / 1;2 / 3;) p(x)")]
    [InlineData("a | b\n--: | :--\n`x\\|y` | *z*", "table[Right,Left](a;b / `x|y`;<i>z</i>)")]
    [InlineData("a | b\n---", "h2(a | b)")]
    [InlineData("a | b\n| --- |", "p(a | b | --- |)")]
    [InlineData("intro\n| a |\n|---|\n| 1 |", "p(intro) table[None](a / 1)")]
    public void Tables(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Theory]
    [InlineData("<!-- note -->\ntext <!-- inner --> more", "p(text  more)")]
    [InlineData("<!--\n# hidden\n-->\n# Shown", "h1(Shown)")]
    [InlineData("<div align=\"center\">\n\n# A\n\n</div>", "h1(A)")]
    [InlineData("<p align=\"center\"><img src=\"a.png\" alt=\"Logo\" width=\"20\"></p>", "p(<img a.png 'Logo'>)")]
    [InlineData("a<br/>b <kbd>Ctrl</kbd> <b>c</b> <a href='d'>e</a>", "p(a<br>b `Ctrl` <b>c</b> <a d>e</a>)")]
    [InlineData("List<string> x < 3", "p(List x < 3)")]
    [InlineData("a < b <i>open", "p(a < b open)")]
    [InlineData("---\ntitle: x\n---\n# A", "code[yaml](title: x) h1(A)")]
    public void HtmlAndFrontMatter(string text, string expected) => Assert.Equal(expected, Outline(text));

    [Fact]
    public void HeadingsGetTheAnchorsGithubGivesThem()
    {
        var document = MarkdownDocument.Parse("# Getting Started\n## What's *new*?\n## What's new?\n## snake_case-1");
        Assert.Equal(["getting-started", "whats-new", "whats-new-1", "snake_case-1"], document.Blocks.Cast<MarkdownHeading>().Select(heading => heading.Anchor));
    }

    [Fact]
    public void BlocksKnowTheirLinesAndKeepTheirKeyWhenOthersChange()
    {
        const string before = "# A\n\ntext\nmore\n\n- x\n  - y\n\nend";
        var first = MarkdownDocument.Parse(before);
        Assert.Equal([1, 3, 6, 9], first.Blocks.Select(block => block.Line));
        Assert.Equal(["# A", "text\nmore", "- x\n  - y", "end"], first.Keys);
        Assert.Equal(7, Assert.IsType<MarkdownList>(first.Blocks[2]).Items[0].Children[1].Line);

        var second = MarkdownDocument.Parse("new\n\n" + before);
        Assert.Equal(first.Keys, second.Keys.Skip(1));
        Assert.NotEqual(first.References, MarkdownDocument.Parse(before + "\n\n[a]: b").References);
    }

    /// <summary>Each of these takes forever in a parser that searches again for every mark. Typing must not be able to stall the preview.</summary>
    [Theory]
    [InlineData("*a ", "")]
    [InlineData("*", "a")]
    [InlineData("*a **a ", "")]
    [InlineData("a**b", "c* ")]
    [InlineData("[", "")]
    [InlineData("![", "")]
    [InlineData("[a](", "")]
    [InlineData("![a", "](b)")]
    [InlineData("[a", "](b)")]
    [InlineData("`", " ``")]
    [InlineData("<!--", "")]
    [InlineData("<a ", "")]
    [InlineData("<b>", "</b>")]
    [InlineData("> ", "")]
    [InlineData("- ", "")]
    [InlineData("_a", "a_")]
    [InlineData("http://a.b", ")")]
    [InlineData("&", "")]
    [InlineData("|", "")]
    [InlineData("- a\n", "")]
    [InlineData("> a\n", "")]
    [InlineData("a\n---|\n", "")]
    [InlineData("[a]: b\n", "[a]")]
    public void HostileTextIsReadInBoundedTime(string opening, string closing)
    {
        const int length = 200_000;
        var text = string.Concat(Enumerable.Repeat(opening, length / opening.Length)) + (closing.Length == 0 ? "" : string.Concat(Enumerable.Repeat(closing, length / closing.Length)));
        var clock = Stopwatch.StartNew();
        var document = MarkdownDocument.Parse(text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"Took {clock.Elapsed}.");
        Assert.InRange(Depth(document.Blocks), 0, 80);
    }

    [Fact]
    public void ALongDocumentIsCutWhereItsRoomRunsOut()
    {
        var page = MarkdownDocument.Parse(string.Concat(Enumerable.Range(0, 50).Select(index => $"paragraph {index}\n\n")));
        Assert.Same(page, page.Take(1_000));
        var cut = page.Take(20);
        Assert.InRange(cut.Blocks.Count, 1, 20);
        Assert.Equal(cut.Blocks.Count, cut.Keys.Count);
        Assert.Equal(page.Keys.Take(cut.Keys.Count), cut.Keys);

        // A long table is worth showing in part. Its key says that it is not the whole one.
        var table = MarkdownDocument.Parse("|a|b|\n|-|-|\n" + string.Concat(Enumerable.Repeat("|1|2|\n", 500)));
        var part = table.Take(100);
        Assert.InRange(Assert.IsType<MarkdownTable>(Assert.Single(part.Blocks)).Rows.Count, 1, 100);
        Assert.NotEqual(table.Keys, part.Keys);
    }

    [Theory]
    [InlineData("<img src=\"a.png\" width=\"120\">", 120.0)]
    [InlineData("<img src=a.png width=120px />", 120.0)]
    [InlineData("<img src='a.png' width='50%'>", null)]
    [InlineData("![a](a.png)", null)]
    public void AnImageCanNameItsWidth(string text, double? width) =>
        Assert.Equal(width, Assert.IsType<MarkdownImage>(Assert.Single(Assert.IsType<MarkdownParagraph>(Assert.Single(MarkdownDocument.Parse(text).Blocks)).Content)).Width);

    [Fact]
    public void ParsingCanBeCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => MarkdownDocument.Parse("text", cancel.Token));
    }

    /// <summary>A makefile copied off the page is of no use with spaces for its tabs. On the page they line up as they do in the parser.</summary>
    [Theory]
    [InlineData("```make\nall:\n\techo hi\n```", "all:\n\techo hi", "all:\n    echo hi")]
    [InlineData("```\na\tb\n\t\n```", "a\tb\n\t", "a   b\n    ")]
    [InlineData("\ta\n\t\tb\tc", "a\n\tb\tc", "a\n    b   c")]
    [InlineData("- ```\n  \ta\n  ```", "\ta", "    a")]
    [InlineData("> ```\n> \ta\tb\n> ```", "\ta\tb", "    a   b")]
    [InlineData("> - ```\n>   \ta\n>   ```", "\ta", "    a")]
    [InlineData("---\nkey:\tvalue\n---", "key:\tvalue", "key:    value")]
    // The indentation ends in the middle of a tab, and the rest of it is spaces.
    [InlineData("  ```\n\ta\tb\n  ```", "  a\tb", "  a b")]
    [InlineData("- ```\n\ta\n  ```", "  a", "  a")]
    [InlineData(">\t\ta", "  a", "  a")]
    [InlineData("-\t\ta", "  a", "  a")]
    public void CodeKeepsItsTabs(string text, string code, string display)
    {
        var block = Code(MarkdownDocument.Parse(text).Blocks);
        Assert.Equal((code, display), (block.Text, block.Display));

        static MarkdownCode Code(IReadOnlyList<MarkdownBlock> blocks) => Assert.Single(blocks) switch
        {
            MarkdownQuote quote => Code(quote.Children),
            MarkdownList list => Code(Assert.Single(list.Items).Children),
            var block => Assert.IsType<MarkdownCode>(block)
        };
    }

    private static int Depth(IEnumerable<MarkdownBlock> blocks) => blocks.Select(block => 1 + block switch
    {
        MarkdownQuote quote => Depth(quote.Children),
        MarkdownList list => list.Items.Select(item => Depth(item.Children)).DefaultIfEmpty().Max(),
        MarkdownParagraph paragraph => InlineDepth(paragraph.Content),
        _ => 0
    }).DefaultIfEmpty().Max();

    private static int InlineDepth(IEnumerable<MarkdownInline> content) => content.Select(inline => 1 + inline switch
    {
        MarkdownEmphasis emphasis => InlineDepth(emphasis.Content),
        MarkdownLink link => InlineDepth(link.Content),
        _ => 0
    }).DefaultIfEmpty().Max();

    private static string Outline(string text) => Blocks(MarkdownDocument.Parse(text).Blocks);

    private static string Blocks(IEnumerable<MarkdownBlock> blocks) => string.Join(' ', blocks.Select(block => block switch
    {
        MarkdownHeading heading => $"h{heading.Level}({Inlines(heading.Content)})",
        MarkdownParagraph paragraph => $"p({Inlines(paragraph.Content)})",
        MarkdownCode code => $"code[{code.Language}]({code.Text.Replace('\n', '|')})",
        MarkdownQuote quote => $"quote{(quote.Alert.Length > 0 ? $"[{quote.Alert}]" : "")}({Blocks(quote.Children)})",
        MarkdownList list => $"{(list.IsOrdered ? $"ol{list.Start}" : "ul")}{(list.IsLoose ? "*" : "")}({string.Join(' ', list.Items.Select(item => $"li{(item.IsChecked is { } done ? done ? "[x]" : "[ ]" : "")}({Blocks(item.Children)})"))})",
        MarkdownTable table => $"table[{string.Join(',', table.Columns)}]({string.Join(" / ", new[] { table.Header }.Concat(table.Rows).Select(row => string.Join(';', row.Select(Inlines))))})",
        MarkdownRule => "hr",
        _ => "?"
    }));

    private static string Inlines(IEnumerable<MarkdownInline> content) => string.Concat(content.Select(inline => inline switch
    {
        MarkdownText plain => plain.Text,
        MarkdownCodeSpan code => $"`{code.Text}`",
        MarkdownEmphasis emphasis => $"<{Tag(emphasis.Style)}>{Inlines(emphasis.Content)}</{Tag(emphasis.Style)}>",
        MarkdownLink link => $"<a {link.Target}{(link.Title.Length > 0 ? $" '{link.Title}'" : "")}>{Inlines(link.Content)}</a>",
        MarkdownImage image => $"<img {image.Source} '{image.Description}'>",
        MarkdownLineBreak => "<br>",
        _ => "?"
    }));

    private static string Tag(MarkdownStyle style) => style switch { MarkdownStyle.Bold => "b", MarkdownStyle.Italic => "i", _ => "s" };
}
