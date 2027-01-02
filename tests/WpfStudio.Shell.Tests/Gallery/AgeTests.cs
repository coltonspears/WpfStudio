using WpfStudio.App.Features.Extensions;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class AgeTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Local));

    [Theory]
    [InlineData(-1, "today")]
    [InlineData(0, "today")]
    [InlineData(1, "yesterday")]
    [InlineData(30, "30 days ago")]
    [InlineData(31, "1 month ago")]
    [InlineData(200, "6 months ago")]
    [InlineData(364, "11 months ago")]
    [InlineData(365, "1 year ago")]
    [InlineData(800, "2 years ago")]
    public void OfCountsInTheLargestUnit(int days, string expected) => Assert.Equal(expected, Age.Of(Now.AddDays(-days), Now));
}
