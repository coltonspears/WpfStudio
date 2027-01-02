using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.App.Features.Extensions.Pictures;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class PictureTests
{
    private const int BytesPerPixel = 4;

    [Theory]
    [InlineData(100, 100)]
    [InlineData(400, 200)]
    public void ReadMakesAWidePictureSmaller(int width, int expected)
    {
        var picture = PictureReader.Read(NewFile(width, height: 50), new PictureLimits(MaxWidth: 200));

        Assert.Equal(expected, Assert.IsAssignableFrom<BitmapSource>(picture).PixelWidth);
        Assert.True(picture?.IsFrozen);
    }

    [Fact]
    public void ReadLeavesOutWhatIsTooNarrow() =>
        Assert.Null(PictureReader.Read(NewFile(width: 90, height: 20), new PictureLimits(MaxWidth: 1000, MinWidth: 240)));

    [Theory]
    [InlineData("")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'/>")]
    public void ReadHasNothingForWhatIsNoPicture(string content) =>
        Assert.Null(PictureReader.Read(System.Text.Encoding.UTF8.GetBytes(content), new PictureLimits(MaxWidth: 200)));

    [Theory]
    [InlineData("#000000", "#1B1D22", true)]
    [InlineData("#FFFFFF", "#1B1D22", false)]
    [InlineData("#FFFFFF", "#FFFFFF", true)]
    [InlineData("#000000", "#FFFFFF", false)]
    public void IsLostOnComparesTheVisiblePart(string icon, string surface, bool expected) =>
        Assert.Equal(expected, NewPicture(40, 40, ColorOf(icon), filledRows: 20).IsLostOn(ColorOf(surface)));

    [Fact]
    public void IsLostOnLeavesAFilledIconAsItIs() =>
        Assert.False(NewPicture(40, 40, Colors.Black, filledRows: 40).IsLostOn(ColorOf("#1B1D22")));

    private static Color ColorOf(string text) => (Color)ColorConverter.ConvertFromString(text);

    private static byte[] NewFile(int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(NewPicture(width, height, Colors.Teal, height)));
        using var stream = new MemoryStream();
        encoder.Save(stream);

        return stream.ToArray();
    }

    // The rows below the filled ones are transparent.
    private static BitmapSource NewPicture(int width, int height, Color color, int filledRows)
    {
        var pixels = new byte[width * height * BytesPerPixel];
        for (var start = 0; start < width * filledRows * BytesPerPixel; start += BytesPerPixel)
        {
            pixels[start] = color.B;
            pixels[start + 1] = color.G;
            pixels[start + 2] = color.R;
            pixels[start + 3] = color.A;
        }

        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * BytesPerPixel);
    }
}
