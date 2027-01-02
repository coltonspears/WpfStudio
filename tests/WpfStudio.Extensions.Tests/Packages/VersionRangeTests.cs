using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Tests.Packages;

public sealed class VersionRangeTests
{
    [Theory]
    [InlineData("[17.0,18.0)", "17.0", true)]
    [InlineData("[17.0,18.0)", "17.14", true)]
    [InlineData("[17.0,18.0)", "18.0", false)]
    [InlineData("[17.0,18.0]", "18.0", true)]
    [InlineData("(17.0,)", "17.0", false)]
    [InlineData("[17.0,)", "99.0", true)]
    [InlineData("[16.0]", "16.0", true)]
    [InlineData("[16.0]", "16.1", false)]
    [InlineData("17.0", "17.0", true)]
    [InlineData("[17,18)", "17.5", true)]
    [InlineData("", "1.0", true)]
    [InlineData("nonsense", "1.0", true)]
    public void ContainsFollowsTheBounds(string range, string version, bool expected)
    {
        Assert.Equal(expected, VersionRange.Parse(range).Contains(Version.Parse(version)));
    }
}
