using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Text.Markdown;

namespace WpfStudio.Core.Tests;

public sealed class MarkdownPreviewParserTests
{
    private static string Plain(IReadOnlyList<MarkdownInline> content) => MarkdownDocument.PlainText(content);

    [Fact]
    public void HeadingsKeepTheirLevelLineAndGitHubAnchor()
    {
        var document = MarkdownParser.Parse("# Getting started\n\nText\n\n## Build & run ##\nSetext one\n==========\nSetext two\n---\n# Getting started\n");
        var headings = document.Blocks.OfType<MarkdownHeading>().ToList();
        Assert.Equal([1, 2, 1, 2, 1], headings.Select(heading => heading.Level));
        Assert.Equal(["Getting started", "Build & run", "Setext one", "Setext two", "Getting started"], headings.Select(heading => Plain(heading.Content)));
        Assert.Equal(["getting-started", "build--run", "setext-one", "setext-two", "getting-started-1"], headings.Select(heading => heading.Anchor));
        Assert.Equal([1, 5, 6, 8, 10], headings.Select(heading => heading.Line));
        Assert.Single(document.Blocks.OfType<MarkdownParagraph>());
    }

    [Fact]
    public void InlineFormattingIsParsed()
    {
        var paragraph = Assert.IsType<MarkdownParagraph>(Assert.Single(MarkdownParser.Parse("Some *emphasis*, __strong__, ~~gone~~ and `code *not em*` here.").Blocks));
        Assert.Collection(paragraph.Content,
            inline => Assert.Equal("Some ", Assert.IsType<MarkdownText>(inline).Text),
            inline => Assert.Equal((MarkdownSpanKind.Emphasis, "emphasis"), (Assert.IsType<MarkdownSpan>(inline).Kind, Plain(((MarkdownSpan)inline).Content))),
            inline => Assert.Equal(", ", Assert.IsType<MarkdownText>(inline).Text),
            inline => Assert.Equal((MarkdownSpanKind.Strong, "strong"), (Assert.IsType<MarkdownSpan>(inline).Kind, Plain(((MarkdownSpan)inline).Content))),
            inline => Assert.Equal(", ", Assert.IsType<MarkdownText>(inline).Text),
            inline => Assert.Equal((MarkdownSpanKind.Strikethrough, "gone"), (Assert.IsType<MarkdownSpan>(inline).Kind, Plain(((MarkdownSpan)inline).Content))),
            inline => Assert.Equal(" and ", Assert.IsType<MarkdownText>(inline).Text),
            inline => Assert.Equal("code *not em*", Assert.IsType<MarkdownCode>(inline).Code),
            inline => Assert.Equal(" here.", Assert.IsType<MarkdownText>(inline).Text));
    }

    [Fact]
    public void NestedEmphasisAndIntrawordUnderscores()
    {
        var paragraph = (MarkdownParagraph)MarkdownParser.Parse("***both*** and snake_case_name and **bold *inner* bold**").Blocks[0];
        var outer = Assert.IsType<MarkdownSpan>(paragraph.Content[0]);
        var inner = Assert.IsType<MarkdownSpan>(Assert.Single(outer.Content));
        Assert.Equal([MarkdownSpanKind.Emphasis, MarkdownSpanKind.Strong], new[] { outer.Kind, inner.Kind }.Order());
        Assert.Equal(" and snake_case_name and ", Assert.IsType<MarkdownText>(paragraph.Content[1]).Text);
        var bold = Assert.IsType<MarkdownSpan>(paragraph.Content[2]);
        Assert.Equal(MarkdownSpanKind.Strong, bold.Kind);
        Assert.Contains(bold.Content, inline => inline is MarkdownSpan { Kind: MarkdownSpanKind.Emphasis });
    }

    [Fact]
    public void LinksImagesAndReferences()
    {
        var text = "See [the docs](docs/guide.md \"Guide\"), [home][site], <https://example.com/a>, https://example.org/x. and ![logo](img/logo.png).\n\n[![Build](badge.svg)](https://ci.example.com)\n\n[site]: https://example.com/  'Site'\n";
        var document = MarkdownParser.Parse(text);
        Assert.Equal(2, document.Blocks.Count);
        var links = ((MarkdownParagraph)document.Blocks[0]).Content.OfType<MarkdownLink>().ToList();
        Assert.Equal(["docs/guide.md", "https://example.com/", "https://example.com/a", "https://example.org/x"], links.Select(link => link.Url));
        Assert.Equal(["Guide", "Site", "", ""], links.Select(link => link.Title));
        Assert.Equal("the docs", Plain(links[0].Content));
        var image = Assert.Single(((MarkdownParagraph)document.Blocks[0]).Content.OfType<MarkdownImage>());
        Assert.Equal(("img/logo.png", "logo"), (image.Url, image.Alt));
        // A badge: an image inside a link.
        var badge = Assert.IsType<MarkdownLink>(Assert.Single(((MarkdownParagraph)document.Blocks[1]).Content));
        Assert.Equal("https://ci.example.com", badge.Url);
        Assert.Equal("badge.svg", Assert.IsType<MarkdownImage>(Assert.Single(badge.Content)).Url);
    }

    [Fact]
    public void RawHtmlStaysText()
    {
        var document = MarkdownParser.Parse("<div align=\"center\">\n  <img src=\"x.png\">\n</div>\n\nInline <b>bold</b> &amp; &copy; text.");
        Assert.Equal("<div align=\"center\">\n  <img src=\"x.png\">\n</div>", Assert.IsType<MarkdownHtmlBlock>(document.Blocks[0]).Text);
        Assert.Equal("Inline <b>bold</b> & © text.", Plain(((MarkdownParagraph)document.Blocks[1]).Content));
    }

    [Fact]
    public void FencedCodeKeepsItsTextAndLanguage()
    {
        var document = MarkdownParser.Parse("```csharp\nvar x = 1;\n\n  // *not emphasis*\n```\n~~~\nplain\n~~~\n\n    indented\n    code\n");
        Assert.Collection(document.Blocks,
            block => Assert.Equal(("csharp", "var x = 1;\n\n  // *not emphasis*"), (((MarkdownCodeBlock)block).Language, ((MarkdownCodeBlock)block).Code)),
            block => Assert.Equal(("", "plain"), (((MarkdownCodeBlock)block).Language, ((MarkdownCodeBlock)block).Code)),
            block => Assert.Equal("indented\ncode", ((MarkdownCodeBlock)block).Code));
    }

    [Fact]
    public void AnUnterminatedFenceRunsToTheEnd()
    {
        var document = MarkdownParser.Parse("Intro\n\n```xml\n<Grid>\n# not a heading\n");
        Assert.Equal(2, document.Blocks.Count);
        var code = Assert.IsType<MarkdownCodeBlock>(document.Blocks[1]);
        Assert.Equal(("xml", "<Grid>\n# not a heading"), (code.Language, code.Code));
        Assert.Equal(3, code.Line);
    }

    [Fact]
    public void QuotesListsAndNesting()
    {
        var text = """
            > Quoted *text*
            continued lazily
            > - item in quote

            - one
            - two
              - nested a
              - nested b

                nested paragraph
            - [x] done
            - [ ] open

            3. three
            4. four
            ---
            """;
        var document = MarkdownParser.Parse(text);
        Assert.Collection(document.Blocks,
            block =>
            {
                var quote = Assert.IsType<MarkdownQuote>(block);
                Assert.Equal("Quoted text continued lazily", Plain(Assert.IsType<MarkdownParagraph>(quote.Blocks[0]).Content));
                Assert.IsType<MarkdownList>(quote.Blocks[1]);
            },
            block =>
            {
                var list = Assert.IsType<MarkdownList>(block);
                Assert.False(list.IsOrdered);
                Assert.Equal(4, list.Items.Count);
                Assert.Equal(5, list.Line);
                var nested = Assert.IsType<MarkdownList>(list.Items[1].Blocks[1]);
                Assert.Equal(2, nested.Items.Count);
                Assert.Equal("nested paragraph", Plain(Assert.IsType<MarkdownParagraph>(nested.Items[1].Blocks[1]).Content));
                Assert.Equal([null, null, true, false], list.Items.Select(item => item.IsChecked));
                Assert.Equal("done", Plain(((MarkdownParagraph)list.Items[2].Blocks[0]).Content));
            },
            block =>
            {
                var list = Assert.IsType<MarkdownList>(block);
                Assert.True(list.IsOrdered);
                Assert.Equal(3, list.Start);
                Assert.Equal(2, list.Items.Count);
            },
            block => Assert.IsType<MarkdownRule>(block));
    }

    [Fact]
    public void PipeTablesWithAlignment()
    {
        var text = "| Key | Value | Note |\n|:----|:-----:|-----:|\n| `a|b` | **1** | x \\| y |\n| short |\nnot a row break\n\nAfter";
        var document = MarkdownParser.Parse(text);
        var table = Assert.IsType<MarkdownTable>(document.Blocks[0]);
        Assert.Equal([MarkdownAlignment.Left, MarkdownAlignment.Center, MarkdownAlignment.Right], table.Alignments);
        Assert.Equal(["Key", "Value", "Note"], table.Header.Select(Plain));
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal("a|b", Assert.IsType<MarkdownCode>(Assert.Single(table.Rows[0][0])).Code);
        Assert.IsType<MarkdownSpan>(Assert.Single(table.Rows[0][1]));
        Assert.Equal("x | y", Plain(table.Rows[0][2]));
        // Short rows are padded to the header's width.
        Assert.Equal(["short", "", ""], table.Rows[1].Select(Plain));
        Assert.Equal("After", Plain(((MarkdownParagraph)document.Blocks[1]).Content));
    }

    [Fact]
    public void ATableNeedsAMatchingDelimiterRow()
    {
        var document = MarkdownParser.Parse("a | b\n--- | --- | ---\n");
        Assert.DoesNotContain(document.Blocks, block => block is MarkdownTable);
    }

    [Fact]
    public void CrLfAndLfGiveTheSameDocument()
    {
        const string text = "# Title\n\nLine one  \nline two\n\n- a\n- b\n\n```\ncode\n```\n";
        var lf = MarkdownParser.Parse(text);
        var crlf = MarkdownParser.Parse(text.Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(lf.Blocks.Select(block => (block.GetType(), block.Line)), crlf.Blocks.Select(block => (block.GetType(), block.Line)));
        Assert.Equal(lf.Sources, crlf.Sources);
        Assert.Contains(((MarkdownParagraph)crlf.Blocks[1]).Content, inline => inline is MarkdownLineBreak);
        Assert.Equal("code", ((MarkdownCodeBlock)crlf.Blocks[3]).Code);
    }

    [Fact]
    public void SourcesIdentifyTopLevelBlocks()
    {
        var document = MarkdownParser.Parse("# A\n\npara one\nstill one\n\n- x\n- y\n");
        Assert.Equal(["# A", "para one\nstill one", "- x\n- y"], document.Sources);
    }

    [Fact]
    public void UnknownSyntaxIsPlainText()
    {
        var document = MarkdownParser.Parse("[^1] and [missing] and *unclosed and <notalink and \\*escaped\\*");
        Assert.Equal("[^1] and [missing] and *unclosed and <notalink and *escaped*", Plain(((MarkdownParagraph)document.Blocks[0]).Content));
    }

    [Fact]
    public void ALargeDocumentParsesQuickly()
    {
        var section = new StringBuilder();
        section.Append("## Section heading with `code`\n\nA paragraph with *emphasis*, **strong**, a [link](https://example.com) and some more words to fill the line.\n\n");
        section.Append("- item one\n- item two with **bold**\n  - nested\n\n| A | B |\n|---|:-:|\n| 1 | 2 |\n\n```csharp\nvar x = 1;\n```\n\n> quoted text\n\n");
        var text = new StringBuilder();
        while (text.Length < 300 * 1024) text.Append(section);
        MarkdownParser.Parse(section.ToString());

        var stopwatch = Stopwatch.StartNew();
        var document = MarkdownParser.Parse(text.ToString());
        stopwatch.Stop();

        Assert.True(document.Blocks.Count > 1000);
        // Well under a second on any machine CI runs on; typically a few tens of milliseconds.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"Parsing took {stopwatch.Elapsed}");
    }

    [Fact]
    public void ParsingCanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => MarkdownParser.Parse("# a\n\nb\n", cancellation.Token));
    }

    [Fact]
    public void PathologicalEmphasisStaysFast()
    {
        var text = string.Concat(Enumerable.Repeat("*a ", 20000));
        var stopwatch = Stopwatch.StartNew();
        MarkdownParser.Parse(text);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Parsing took {stopwatch.Elapsed}");
    }
    private static int QuoteDepth(MarkdownBlock? block)
    {
        var depth = 0;
        while (block is MarkdownQuote quote) { depth++; block = quote.Blocks.FirstOrDefault(); }
        return depth;
    }

    [Fact]
    public void AHundredThousandQuoteMarkersNestOnlyToTheLimit()
    {
        var text = new string('>', 100_000) + " deep";
        var document = MarkdownParser.Parse(text);

        var block = Assert.Single(document.Blocks);
        Assert.Equal(MarkdownParser.MaximumNesting, QuoteDepth(block));
        while (block is MarkdownQuote quote) block = Assert.Single(quote.Blocks);
        // The markers past the limit are the innermost paragraph's text.
        Assert.EndsWith("> deep", Plain(Assert.IsType<MarkdownParagraph>(block).Content), StringComparison.Ordinal);
    }

    [Fact]
    public void DeeplyNestedListsNestOnlyToTheLimit()
    {
        var indented = string.Concat(Enumerable.Range(0, 1_000).Select(level => new string(' ', 2 * level) + "- item " + level + "\n"));
        var oneLine = string.Concat(Enumerable.Repeat("1. ", 50_000)) + "last";

        foreach (var text in new[] { indented, oneLine })
        {
            var depth = 0;
            MarkdownBlock? block = Assert.Single(MarkdownParser.Parse(text).Blocks);
            while (block is MarkdownList list) { depth++; block = list.Items[0].Blocks.LastOrDefault(); }
            Assert.Equal(MarkdownParser.MaximumNesting, depth);
        }
    }

    [Fact]
    public void DeeplyNestedImagesAndEmphasisStayShallow()
    {
        var images = string.Concat(Enumerable.Repeat("![", 20_000)) + "x" + string.Concat(Enumerable.Repeat("](u)", 20_000));
        Assert.Single(MarkdownParser.Parse(images).Blocks);

        var emphasis = string.Concat(Enumerable.Repeat("*a ", 900)) + "b" + string.Concat(Enumerable.Repeat(" a*", 900));
        var paragraph = Assert.IsType<MarkdownParagraph>(Assert.Single(MarkdownParser.Parse(emphasis).Blocks));
        Assert.True(SpanDepth(paragraph.Content) <= MarkdownParser.MaximumNesting);
        Assert.Contains("b", Plain(paragraph.Content), StringComparison.Ordinal);

        static int SpanDepth(IReadOnlyList<MarkdownInline> content) =>
            content.OfType<MarkdownSpan>().Select(span => 1 + SpanDepth(span.Content)).DefaultIfEmpty(0).Max();
    }

    [Fact]
    public void ABlockWithTheSameSourceRendersDifferentlyWhenItsDefinitionChanges()
    {
        var before = MarkdownParser.Parse("See [guide][target].\n\n# Title\n\n[target]: old.md\n");
        var after = MarkdownParser.Parse("See [guide][target].\n\n# Title\n\n[target]: new.md\n");

        Assert.Equal(before.Sources[0], after.Sources[0]);
        Assert.False(MarkdownComparison.RendersSame(before.Blocks[0], after.Blocks[0]));
        Assert.True(MarkdownComparison.RendersSame(before.Blocks[1], after.Blocks[1]));
    }

    [Fact]
    public void BlocksThatOnlyMovedRenderTheSame()
    {
        const string body = "> *quote* with [a link](x.md)\n\n- [x] done\n- **two**\n\n| a | b |\n|:--|--:|\n| `1` | ![p](p.png) |\n";
        var before = MarkdownParser.Parse(body);
        var after = MarkdownParser.Parse("New first paragraph.\n\n" + body);

        Assert.Equal(before.Blocks.Count + 1, after.Blocks.Count);
        for (var i = 0; i < before.Blocks.Count; i++)
        {
            Assert.NotEqual(before.Blocks[i].Line, after.Blocks[i + 1].Line);
            Assert.True(MarkdownComparison.RendersSame(before.Blocks[i], after.Blocks[i + 1]));
        }
        Assert.False(MarkdownComparison.RendersSame(before.Blocks[1], MarkdownParser.Parse(body.Replace("[x]", "[ ]", StringComparison.Ordinal)).Blocks[1]));
    }
}
