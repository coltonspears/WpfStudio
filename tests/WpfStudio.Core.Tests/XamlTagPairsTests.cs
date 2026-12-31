using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class XamlTagPairsTests
{
    // '|' is the caret. The names found are put in brackets.
    [Theory]
    [InlineData("<Gr|id><Button/></Grid>", "<[Grid]><Button/></[Grid]>")]
    [InlineData("<|Grid></Grid>", "<[Grid]></[Grid]>")]
    [InlineData("<Grid></Grid|>", "<[Grid]></[Grid]>")]
    [InlineData("<Grid><Gri|d A=\"a>b\"><Grid/></Grid></Grid>", "<Grid><[Grid] A=\"a>b\"><Grid/></[Grid]></Grid>")]
    [InlineData("<Grid><Grid></Gr|id></Grid>", "<Grid><[Grid]></[Grid]></Grid>")]
    [InlineData("<a:B.C|><!-- </a:B.C> --><![CDATA[<x>]]></a:B.C>", "<[a:B.C]><!-- </a:B.C> --><![CDATA[<x>]]></[a:B.C]>")]
    [InlineData("<?xml version=\"1.0\"?><Pa|ge>text</Page>", "<?xml version=\"1.0\"?><[Page]>text</[Page]>")]
    public void TheTwoTagsOfAnElementAreFound(string marked, string expected)
    {
        var caret = marked.IndexOf('|');
        var text = marked.Remove(caret, 1);
        var pair = XamlTagPairs.At(text, caret);
        Assert.NotNull(pair);
        foreach (var name in new[] { pair.Value.Own, pair.Value.Partner }.OrderByDescending(name => name.Start))
            text = text.Insert(name.End, "]").Insert(name.Start, "[");
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("<Gr|id/>")]
    [InlineData("<Grid A|=\"b\"></Grid>")]
    // A tag being written is not that of the element around it.
    [InlineData("<Grid><Gri|d </Grid>")]
    [InlineData("<Grid><Gri|d>")]
    [InlineData("<Grid><Bord|er></Grid>")]
    [InlineData("<Grid><Border></Gr|id>")]
    [InlineData("</Gr|id>")]
    [InlineData("a < b|")]
    [InlineData("|")]
    public void WhatHasNoPartnerIsLeftAlone(string marked)
    {
        var caret = marked.IndexOf('|');
        Assert.Null(XamlTagPairs.At(marked.Remove(caret, 1), caret));
    }
}
