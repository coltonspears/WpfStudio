using WpfStudio.App.Features.Extensions.Pictures;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class ReadmePicturesTests
{
    private static readonly Uri Readme = new("https://raw.githubusercontent.com/ada/sample/master/README.md");

    [Theory]
    [InlineData("![Light](art/light.png)", "https://raw.githubusercontent.com/ada/sample/master/art/light.png")]
    [InlineData("[![Light](art/light.png)](https://example.org)", "https://raw.githubusercontent.com/ada/sample/master/art/light.png")]
    [InlineData("- Look:\n  ![Light](art/light.png)", "https://raw.githubusercontent.com/ada/sample/master/art/light.png")]
    [InlineData("| One |\n|---|\n| ![Light](art/light.png) |", "https://raw.githubusercontent.com/ada/sample/master/art/light.png")]
    [InlineData("![Light](https://github.com/ada/sample/blob/master/art/light.png)", "https://github.com/ada/sample/raw/master/art/light.png")]
    public void OfFindsAPictureWhereverItStands(string text, string expected) =>
        Assert.Equal(expected, Assert.Single(ReadmePictures.Of(text, Readme)).AbsoluteUri);

    [Theory]
    [InlineData("![Build](https://ci.example.org/badge.png)")]
    [InlineData("![Build](art/build.svg)")]
    [InlineData("![Light](http://github.com/ada/sample/light.png)")]
    [InlineData("![Light](file:///c:/light.png)")]
    [InlineData("![Light](https://github.com.example.org/light.png)")]
    [InlineData("No picture at all")]
    public void OfLeavesOutBadgesAndOtherSites(string text) => Assert.Empty(ReadmePictures.Of(text, Readme));

    [Fact]
    public void OfNamesAPictureOnce() => Assert.Single(ReadmePictures.Of("![One](a.png)\n\n![Again](a.png)", Readme));
}
