using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>Units and digits as BenchmarkDotNet's summary tables write them, in every culture.</summary>
public sealed class BenchmarkFormatTests
{
    [Theory]
    [InlineData(0.01234, "0.0123 ns")]
    [InlineData(1.23456, "1.235 ns")]
    [InlineData(12.3456, "12.35 ns")]
    [InlineData(999.94, "999.9 ns")]
    [InlineData(1234.6, "1.235 \u03BCs")]
    [InlineData(123456d, "123.5 \u03BCs")]
    [InlineData(1_534_000.5, "1.534 ms")]
    [InlineData(100_400_000d, "100.4 ms")]
    [InlineData(2_500_000_000d, "2.500 s")]
    [InlineData(1_234_000_000_000d, "1,234 s")]
    public void TimesTakeTheLargestUnitThatKeepsTheValueAtOneOrMore(double nanoseconds, string expected) => Assert.Equal(expected, BenchmarkFormat.Time(nanoseconds));

    [Theory]
    [InlineData(0d, "-")]
    [InlineData(40d, "40 B")]
    [InlineData(1023d, "1,023 B")]
    [InlineData(1200d, "1.17 KB")]
    [InlineData(1048576d, "1.00 MB")]
    [InlineData(3221225472d, "3.00 GB")]
    public void SizesAreInUnitsOf1024AndNoAllocationIsADash(double bytes, string expected) => Assert.Equal(expected, BenchmarkFormat.Size(bytes));

    [Fact]
    public void UnknownValuesAreEmptyAndTheRestHaveFixedDigits()
    {
        Assert.Equal("", BenchmarkFormat.Time(null));
        Assert.Equal("", BenchmarkFormat.Time(double.NaN));
        Assert.Equal("", BenchmarkFormat.Size(null));
        Assert.Equal("", BenchmarkFormat.Ratio(null));
        Assert.Equal("", BenchmarkFormat.Collections(null));
        Assert.Equal("-", BenchmarkFormat.Collections(0));
        Assert.Equal("0.0763", BenchmarkFormat.Collections(0.07629));
        Assert.Equal("2.00", BenchmarkFormat.Ratio(2.0001));
        Assert.Equal("+12.5%", BenchmarkFormat.Percent(0.125));
        Assert.Equal("-3.0%", BenchmarkFormat.Percent(-0.03));
        Assert.Equal("0.0%", BenchmarkFormat.Percent(0));
        Assert.Equal("+64 B", BenchmarkFormat.SizeChange(64));
        Assert.Equal("-1.00 KB", BenchmarkFormat.SizeChange(-1024));
        Assert.Equal("", BenchmarkFormat.SizeChange(0));
    }

    [Fact]
    public void TheCultureOfTheMachineDoesNotChangeTheText()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1.235 \u03BCs", BenchmarkFormat.Time(1234.6));
            Assert.Equal("1.17 KB", BenchmarkFormat.Size(1200));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }
}
