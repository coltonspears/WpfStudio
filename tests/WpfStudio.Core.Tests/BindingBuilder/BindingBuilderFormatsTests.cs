using WpfStudio.Core.Xaml;

namespace WpfStudio.Core.Tests.BindingBuilder;

/// <summary>The StringFormat sample: a value of the path's type, formatted as WPF does by default (en-US), whatever this machine's culture.</summary>
public sealed class BindingBuilderFormatsTests
{
    [Theory]
    [InlineData("{0:N2}", "decimal", "1,234.50")]
    [InlineData("N2", "double", "1,234.50")]
    [InlineData("{0:C}", "decimal?", "$1,234.50")]
    [InlineData("{0:P0}", "double", "26")]
    [InlineData("{0:yyyy-MM-dd}", "DateTime", "2026-03-14")]
    [InlineData("{0:HH:mm}", null, "09:26")]
    [InlineData("{0:d}", null, "3/14/2026")]
    [InlineData("{0:N2}", null, "1,234.50")]
    [InlineData("Total: {0}", "int", "Total: 1234")]
    [InlineData("[{0}]", "string", "[Text]")]
    public void TheSampleFormatsAValueOfThePathsType(string format, string? type, string expected)
        => Assert.StartsWith(expected, BindingBuilderFormats.Sample(format, type));

    [Fact]
    public void ABrokenFormatSaysHowToWriteOneAndNoFormatShowsNothing()
    {
        Assert.StartsWith("Not a format", BindingBuilderFormats.Sample("{0:N2", "double"));
        Assert.Equal("", BindingBuilderFormats.Sample("", "double"));
        Assert.Equal("", BindingBuilderFormats.Sample(null, null));
        Assert.Contains("en-US", BindingBuilderFormats.Sample("{0:N2}", "double"));
    }

    [Fact]
    public void EveryPresetFormatsWithoutError()
    {
        foreach (var preset in BindingBuilderFormats.Presets)
        {
            Assert.DoesNotContain("Not a format", BindingBuilderFormats.Sample(preset, null));
            Assert.Equal(preset, BindingBuilderMarkup.FormatOf(BindingBuilderMarkup.Parse(new BindingBuilderMarkup { Path = "Value", StringFormat = BindingBuilderMarkup.StringFormatValue(preset) }.Write())!.StringFormat));
        }
    }
}
