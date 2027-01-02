using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Tests.Templates;

public sealed class TemplateTextTests
{
    private static readonly Dictionary<string, string> Values = new() { ["$a$"] = "1", ["$framework$"] = "10.0", ["$name$"] = "Ada" };

    [Theory]
    [InlineData("x$a$y $b$ $5", "x1y $b$ $5")]
    [InlineData("$if$ ($framework$ >= 9.0)new$else$old$endif$!", "new!")]
    [InlineData("$if$ ($framework$ < 9)old$elseif$ ($name$ == ada)Ada $a$$elseif$ ($name$ != x)third$else$last$endif$", "Ada 1")]
    [InlineData("$if$ ($a$ == 2)a$if$ ($a$ == 1)b$endif$c$else$d$if$ ($a$ == 1)e$endif$$endif$f", "def")]
    [InlineData("$if$ ($wanted$)yes$endif$no", "no")]
    [InlineData("$else$ $endif$", "$else$ $endif$")]
    public void ParametersAndConditionsAreFilledIn(string text, string expected) => Assert.Equal(expected, TemplateText.Fill(text, Values));
}
