using System.Text;
using WpfStudio.Core.Files.QuickLook;

namespace WpfStudio.Core.Tests;

public sealed class QuickLookTests
{
    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 }, "x.png", "PNG image", QuickLookFamily.Image)]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "x.jpg", "JPEG image", QuickLookFamily.Image)]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "x.gif", "GIF image", QuickLookFamily.Image)]
    [InlineData(new byte[] { 0, 0, 1, 0, 2, 0 }, "app.ico", "Icon", QuickLookFamily.Image)]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0 }, "Lib.dll", "Windows library (PE)", QuickLookFamily.Program)]
    [InlineData(new byte[] { 0x50, 0x4B, 3, 4, 20, 0 }, "Pkg.1.0.0.nupkg", "NuGet package (zip)", QuickLookFamily.Archive)]
    [InlineData(new byte[] { 0x50, 0x4B, 3, 4, 20, 0 }, "data.zip", "Zip archive", QuickLookFamily.Archive)]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, "doc.pdf", "PDF document", QuickLookFamily.Document)]
    [InlineData(new byte[] { 0, 1, 0, 0, 0, 0x10 }, "Font.ttf", "TrueType font", QuickLookFamily.Font)]
    [InlineData(new byte[] { 0x4F, 0x54, 0x54, 0x4F }, "Font.otf", "OpenType font (CFF)", QuickLookFamily.Font)]
    [InlineData(new byte[] { 0x42, 0x53, 0x4A, 0x42 }, "App.pdb", "Portable PDB debugging symbols", QuickLookFamily.Data)]
    [InlineData(new byte[] { 1, 2, 3 }, "blob.bin", "Binary file of an unrecognised type", QuickLookFamily.Unknown)]
    [InlineData(new byte[0], "empty.bin", "Binary file of an unrecognised type", QuickLookFamily.Unknown)]
    public void FilesAreRecognisedByTheirFirstBytes(byte[] header, string name, string description, QuickLookFamily family)
    {
        var type = QuickLookFileTypes.Detect(header, name);
        Assert.Equal((description, family), (type.Description, type.Family));
    }

    [Fact]
    public void ImagesAreChosenByExtensionAndProgramsAreNeverOpenedOutside()
    {
        Assert.True(QuickLookFileTypes.IsImage(@"C:\App\Assets\Logo.PNG"));
        Assert.True(QuickLookFileTypes.IsImage("icon.tiff"));
        Assert.False(QuickLookFileTypes.IsImage("README.md"));
        Assert.True(QuickLookFileTypes.OpensInViewer("logo.png"));
        Assert.True(QuickLookFileTypes.OpensInViewer("Manual.PDF"));
        Assert.False(QuickLookFileTypes.OpensInViewer("Setup.exe"));
        Assert.False(QuickLookFileTypes.OpensInViewer("run.cmd"));
        Assert.False(QuickLookFileTypes.OpensInViewer("tool.py"));
    }

    [Fact]
    public void ANetAssemblyShowsItsNameAndTargetFramework()
    {
        var path = typeof(QuickLookTests).Assembly.Location;
        using var stream = File.OpenRead(path);
        var info = QuickLookFileTypes.ReadAssembly(stream);
        Assert.NotNull(info);
        Assert.Equal("WpfStudio.Core.Tests", info.Name);
        Assert.StartsWith("net", info.TargetFramework, StringComparison.Ordinal);
        Assert.Equal("Any CPU", info.Architecture);
    }

    [Fact]
    public void AFileThatIsNotAnAssemblyGivesNoAssemblyInfo()
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes("MZ but not really a program"));
        Assert.Null(QuickLookFileTypes.ReadAssembly(stream));
    }

    [Theory]
    [InlineData(".NETCoreApp,Version=v8.0", "net8.0")]
    [InlineData(".NETFramework,Version=v4.7.2", "net472")]
    [InlineData(".NETStandard,Version=v2.0", "netstandard2.0")]
    [InlineData("Silverlight", "Silverlight")]
    public void FrameworkNamesAreShortened(string attribute, string expected) => Assert.Equal(expected, QuickLookFileTypes.FrameworkName(attribute));

    [Fact]
    public void HexRowsShowOffsetBytesAndText()
    {
        var bytes = Encoding.ASCII.GetBytes("Hello, hex view!\0\u0001AB");
        var rows = QuickLookHex.Rows(bytes, 0x100);
        Assert.Equal(2, rows.Count);
        Assert.Equal("00000100", rows[0].Offset);
        Assert.Equal("48 65 6C 6C 6F 2C 20 68  65 78 20 76 69 65 77 21", rows[0].Hex);
        Assert.Equal("Hello, hex view!", rows[0].Text);
        Assert.Equal("00000110", rows[1].Offset);
        Assert.Equal(rows[0].Hex.Length, rows[1].Hex.Length);
        Assert.StartsWith("00 01 41 42 ", rows[1].Hex, StringComparison.Ordinal);
        Assert.Equal("..AB", rows[1].Text);
        Assert.Empty(QuickLookHex.Rows([]));
    }

    [Fact]
    public void NamesSortAsPeopleReadThem()
    {
        string[] names = ["icon10.png", "Icon2.png", "icon1.png", "about.png", "icon02.png", "zeta.png"];
        Assert.Equal(["about.png", "icon1.png", "Icon2.png", "icon02.png", "icon10.png", "zeta.png"], names.Order(QuickLookNaturalComparer.Instance));
    }

    [Fact]
    public void ArrowsMoveBetweenTheImagesOfAFolder()
    {
        var images = QuickLookSiblings.Images([Path.Combine("A", "b10.png"), Path.Combine("A", "notes.txt"), Path.Combine("A", "b2.ico"), Path.Combine("A", "a.jpg")]);
        Assert.Equal(["a.jpg", "b2.ico", "b10.png"], images.Select(Path.GetFileName));
        Assert.Equal(images[1], QuickLookSiblings.Neighbour(images, images[0], 1));
        Assert.Equal(images[0], QuickLookSiblings.Neighbour(images, images[1], -1));
        Assert.Null(QuickLookSiblings.Neighbour(images, images[2], 1));
        Assert.Null(QuickLookSiblings.Neighbour(images, images[0], -1));
        Assert.Equal("2 of 3", QuickLookSiblings.Position(images, images[1].ToUpperInvariant()));
    }

    [Fact]
    public void ZoomMovesThroughStepsAndFitNeverEnlarges()
    {
        Assert.Equal(1.5, QuickLookZoom.In(1));
        Assert.Equal(0.75, QuickLookZoom.Out(1));
        Assert.Equal(0.5, QuickLookZoom.In(0.4));
        Assert.Equal(1 / 3d, QuickLookZoom.Out(0.4));
        Assert.Equal(QuickLookZoom.Maximum, QuickLookZoom.In(QuickLookZoom.Maximum));
        Assert.Equal(0.05, QuickLookZoom.Out(0.05));
        Assert.Equal(1, QuickLookZoom.Fit(16, 16, 800, 600));
        Assert.Equal(0.5, QuickLookZoom.Fit(1600, 1000, 800, 600));
        Assert.Equal("33%", QuickLookZoom.Percent(1 / 3d));
    }

    [Fact]
    public void VeryLargePicturesAreDecodedReduced()
    {
        Assert.Equal(1, QuickLookDecodeBudget.Scale(8192, 4000));
        Assert.Equal((8192, 4096), QuickLookDecodeBudget.Reduced(20000, 10000, QuickLookDecodeBudget.Scale(20000, 10000)!.Value));
        Assert.Equal((4096, 8192), QuickLookDecodeBudget.Reduced(10000, 20000, QuickLookDecodeBudget.Scale(10000, 20000)!.Value));
        // Within the side limit but over the pixel budget: reduced to 8,192 × 8,192 pixels' worth.
        var (width, height) = QuickLookDecodeBudget.Reduced(10_000, 10_000, QuickLookDecodeBudget.Scale(10_000, 10_000, maximumSide: 100_000)!.Value);
        Assert.InRange((long)width * height, QuickLookDecodeBudget.FramePixels - 20_000, QuickLookDecodeBudget.FramePixels + 20_000);
        Assert.Equal(1, QuickLookDecodeBudget.Scale(8000, 8000, maximumSide: 100_000));
        // A frame that would shrink below one pixel, or has none, is not shown at all.
        Assert.Null(QuickLookDecodeBudget.Scale(1_000_000, 1));
        Assert.Null(QuickLookDecodeBudget.Scale(0, 10));
    }

    [Fact]
    public void OnlyTheFramesThatFitTheBudgetAreDecoded()
    {
        // A compressed multi-page TIFF: 10,000 pages of 20,000 × 20,000 pixels. Each page alone is reduced to the frame
        // budget, and only two such pages fit the budget for the whole file.
        var pages = Enumerable.Repeat((20_000, 20_000), 10_000).ToList();
        Assert.Equal(2, QuickLookDecodeBudget.FramesToDecode(pages));

        var icons = new List<(int, int)> { (16, 16), (32, 32), (48, 48), (256, 256) };
        Assert.Equal(4, QuickLookDecodeBudget.FramesToDecode(icons));
        Assert.Equal(QuickLookDecodeBudget.MaximumFrames, QuickLookDecodeBudget.FramesToDecode(Enumerable.Repeat((64, 64), 5_000).ToList()));
        // A frame that cannot be shown costs nothing.
        Assert.Equal(3, QuickLookDecodeBudget.FramesToDecode([(1_000_000, 1), (100, 100), (100, 100)]));
        Assert.Equal(0, QuickLookDecodeBudget.FramesToDecode([]));
    }

    [Fact]
    public void SizesAndColoursReadTheSameOnEveryMachine()
    {
        Assert.Equal("1 byte", QuickLookFormat.Size(1));
        Assert.Equal("900 bytes", QuickLookFormat.Size(900));
        Assert.Equal("1.5 KB", QuickLookFormat.Size(1536));
        Assert.Equal("2.0 MB", QuickLookFormat.Size(2 * 1024 * 1024));
        Assert.Equal("32 × 16", QuickLookFormat.Pixels(32, 16));
        Assert.Equal("#FF8000", QuickLookFormat.Color(255, 255, 128, 0));
        Assert.Equal("#80FF8000", QuickLookFormat.Color(128, 255, 128, 0));
    }
}
