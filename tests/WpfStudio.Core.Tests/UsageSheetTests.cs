using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.Core.Tests;

public sealed class UsageSheetTests
{
    private static byte[] Picture(byte shade) => SnapshotPng.Encode(new(60, 30, [.. Enumerable.Repeat(shade, 60 * 30 * 4)]));

    [Theory]
    [InlineData(1, 60, 30)]
    [InlineData(2, 68, 15)]
    [InlineData(3, 68, 38)]
    [InlineData(9, 76, 46)]
    [InlineData(40, 76, 136)]
    public void ThePicturesStandInRowsOnOneSheet(int count, int width, int height)
    {
        var sheet = SnapshotPng.Decode(UsageSheet.Make([.. Enumerable.Range(0, count).Select(index => Picture((byte)(index * 5)))])!);
        Assert.Equal((width, height), (sheet.Width, sheet.Height));
        // The last picture that fits is in the last row, and keeps its shade.
        Assert.Equal(0, sheet.Pixels[0]);
        if (count == 2) Assert.Equal((255, 5), (sheet.Pixels[33 * 4], sheet.Pixels[40 * 4]));
    }

    [Fact]
    public void WithoutPicturesThereIsNoSheet() => Assert.Null(UsageSheet.Make([]));
}
