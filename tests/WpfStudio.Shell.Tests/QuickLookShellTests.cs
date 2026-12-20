using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

public sealed class QuickLookShellTests
{
    /// <summary>A PNG of one colour, made here so the test needs no file of its own.</summary>
    private static byte[] Png(int width, int height, Color color)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = color.A;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>An icon holding PNG images of the given sizes, as Windows Vista and later write them.</summary>
    private static byte[] Ico(params int[] sizes)
    {
        var images = sizes.Select(size => Png(size, size, Colors.SteelBlue)).ToArray();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Length);
        var offset = 6 + 16 * images.Length;
        for (var i = 0; i < images.Length; i++)
        {
            writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) writer.Write(image);
        writer.Flush();
        return stream.ToArray();
    }

    private static async Task<string> WriteAsync(ShellTestContext test, string name, byte[] bytes)
    {
        var path = Path.GetFullPath(Path.Combine(test.Root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    /// <summary>A picture opens in a tab of its own; the tab's Quick look button lays the overlay over it.</summary>
    private static async Task LookAtPictureAsync(ShellTestContext test, string path)
    {
        await test.Shell.OpenDocumentAsync(path);
        await test.Shell.Images.Find(path)!.ShowQuickLookCommand.ExecuteAsync(null);
    }

    private sealed class FakeQuickLookDesktop : IQuickLookDesktop
    {
        public List<BitmapSource> Images { get; } = [];
        public List<string> Opened { get; } = [];

        public bool TrySetImage(BitmapSource image)
        {
            Images.Add(image);
            return true;
        }

        public void OpenWithDefaultApp(string path) => Opened.Add(path);
    }

    [Fact]
    public async Task QuickLookOnAnImageTabShowsThePictureWithItsSize()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "Assets/logo.png", Png(3, 2, Colors.Red));

        // Opening the picture gives it a tab and nothing more.
        await test.Shell.OpenDocumentAsync(path);
        var tab = test.Shell.Images.Find(path)!;
        Assert.Same(tab, test.Shell.ActiveTab);
        Assert.False(test.Shell.QuickLook.IsOpen);

        await tab.ShowQuickLookCommand.ExecuteAsync(null);

        var quickLook = test.Shell.QuickLook;
        Assert.True(quickLook.IsOpen);
        Assert.Same(tab, test.Shell.ActiveTab);
        Assert.Empty(test.Shell.Documents);
        Assert.True(quickLook.IsPicture);
        Assert.False(quickLook.IsHex);
        Assert.Equal("logo.png", quickLook.FileName);
        var frame = Assert.Single(quickLook.Frames);
        Assert.Same(frame, quickLook.SelectedFrame);
        Assert.Equal((3, 2), (frame.PixelWidth, frame.PixelHeight));
        Assert.True(frame.Image.IsFrozen);
        Assert.Contains("PNG image", quickLook.Info, StringComparison.Ordinal);
        Assert.Contains("3 × 2 pixels", quickLook.Info, StringComparison.Ordinal);
        Assert.DoesNotContain("shown reduced", quickLook.Info, StringComparison.Ordinal);
        Assert.False(quickLook.HasFrames);
        Assert.True(quickLook.CanOpenInDefaultApp);
        Assert.False(quickLook.CanOpenAsText);
        // The designer's native preview hides while the overlay is over it.
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        // The file is read into memory: it can be replaced while it is shown.
        await File.WriteAllBytesAsync(path, Png(1, 1, Colors.Blue));

        quickLook.CloseCommand.Execute(null);

        Assert.False(quickLook.IsOpen);
        Assert.Empty(quickLook.Frames);
        Assert.Null(quickLook.Image);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        // The tab was under the overlay all along, and is what is left.
        Assert.Same(tab, Assert.Single(test.Shell.OpenTabs));
    }

    [Fact]
    public async Task QuickLookOnATabWhoseFileIsGoneSaysSo()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "logo.png", Png(3, 2, Colors.Red));
        await test.Shell.OpenDocumentAsync(path);
        File.Delete(path);

        await test.Shell.Images.Find(path)!.ShowQuickLookCommand.ExecuteAsync(null);

        Assert.False(test.Shell.QuickLook.IsOpen);
        Assert.StartsWith("logo.png is no longer on disk", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZoomFitsTheViewAndStepsFromThere()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "big.png", Png(400, 200, Colors.Green));
        await LookAtPictureAsync(test, path);
        var quickLook = test.Shell.QuickLook;

        quickLook.SetViewport(200, 200);
        Assert.Equal(0.5, quickLook.Zoom);
        Assert.Equal((200d, 100d), (quickLook.DisplayWidth, quickLook.DisplayHeight));
        quickLook.ZoomInCommand.Execute(null);
        Assert.Equal(2 / 3d, quickLook.Zoom);
        Assert.False(quickLook.IsFit);
        // Resizing no longer refits once the user zoomed.
        quickLook.SetViewport(100, 100);
        Assert.Equal(2 / 3d, quickLook.Zoom);
        quickLook.ActualSizeCommand.Execute(null);
        Assert.Equal("100%", quickLook.ZoomText);
        quickLook.ZoomInCommand.Execute(null);
        Assert.True(quickLook.IsMagnified);
        quickLook.FitCommand.Execute(null);
        Assert.Equal(0.25, quickLook.Zoom);
    }

    [Fact]
    public async Task AnIconListsEverySizeAndOpensOnTheLargest()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "app.ico", Ico(16, 48, 32));

        await LookAtPictureAsync(test, path);

        var quickLook = test.Shell.QuickLook;
        // Smallest first, not the file's order (16, 48, 32).
        Assert.Equal([16, 32, 48], quickLook.Frames.Select(frame => frame.PixelWidth));
        Assert.True(quickLook.HasFrames);
        Assert.Equal(48, quickLook.SelectedFrame!.PixelWidth);
        Assert.Contains("3 sizes", quickLook.Info, StringComparison.Ordinal);
        quickLook.SelectedFrame = quickLook.Frames[0];
        Assert.Contains("16 × 16 pixels", quickLook.Info, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABinaryFileShowsHexRowsAndCanStillOpenAsText()
    {
        await using var test = new ShellTestContext();
        var bytes = Encoding.ASCII.GetBytes("PK\u0003\u0004 a zip that is only forty bytes long..");
        var path = await WriteAsync(test, "bundle.zip", bytes);

        await test.Shell.OpenDocumentAsync(path);

        var quickLook = test.Shell.QuickLook;
        Assert.True(quickLook.IsOpen);
        Assert.True(quickLook.IsHex);
        Assert.False(quickLook.IsPicture);
        Assert.Null(quickLook.Image);
        Assert.Equal(3, quickLook.HexRows.Count);
        Assert.Equal("00000000", quickLook.HexRows[0].Offset);
        Assert.StartsWith("50 4B 03 04 ", quickLook.HexRows[0].Hex, StringComparison.Ordinal);
        Assert.Equal("00000020", quickLook.HexRows[2].Offset);
        Assert.Contains("Zip archive", quickLook.Info, StringComparison.Ordinal);
        Assert.Contains("bytes", quickLook.Info, StringComparison.Ordinal);
        Assert.Equal("", quickLook.HexNote);
        Assert.False(quickLook.CanOpenInDefaultApp);
        Assert.True(quickLook.CanOpenAsText);

        await quickLook.OpenAsTextCommand.ExecuteAsync(null);

        Assert.False(quickLook.IsOpen);
        Assert.Equal(path, Path.GetFullPath(test.Shell.ActiveDocument!.State.Path), ignoreCase: true);
    }

    [Fact]
    public async Task AProgramIsNeverOpenedInItsDefaultApp()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "tool.exe", Encoding.ASCII.GetBytes("MZ not really a program"));
        await test.Shell.OpenDocumentAsync(path);
        var quickLook = test.Shell.QuickLook;
        var windows = new FakeQuickLookDesktop();
        quickLook.Windows = windows;

        Assert.False(quickLook.CanOpenInDefaultApp);
        quickLook.OpenInDefaultAppCommand.Execute(null);

        Assert.Empty(windows.Opened);
        Assert.Contains("Windows program or library", quickLook.Info, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LeftAndRightMoveBetweenThePicturesOfTheFolder()
    {
        await using var test = new ShellTestContext();
        var first = await WriteAsync(test, "Icons/a1.png", Png(1, 1, Colors.Red));
        var middle = await WriteAsync(test, "Icons/a2.png", Png(2, 2, Colors.Red));
        var last = await WriteAsync(test, "Icons/a10.png", Png(10, 10, Colors.Red));
        await WriteAsync(test, "Icons/notes.txt", Encoding.ASCII.GetBytes("not a picture"));

        await LookAtPictureAsync(test, middle);
        var quickLook = test.Shell.QuickLook;
        Assert.Equal("2 of 3", quickLook.PositionText);

        await quickLook.NextCommand.ExecuteAsync(null);
        Assert.Equal(last, quickLook.Path, ignoreCase: true);
        Assert.Equal(10, quickLook.SelectedFrame!.PixelWidth);
        Assert.Equal("3 of 3", quickLook.PositionText);

        await quickLook.NextCommand.ExecuteAsync(null);
        Assert.Equal(last, quickLook.Path, ignoreCase: true);
        Assert.Equal("This is the last picture in the folder", test.Shell.Status);

        await quickLook.PreviousCommand.ExecuteAsync(null);
        await quickLook.PreviousCommand.ExecuteAsync(null);
        Assert.Equal(first, quickLook.Path, ignoreCase: true);
        Assert.True(quickLook.IsOpen);
        Assert.Empty(test.Shell.Documents);
        // Looking at the folder's other pictures opens no tabs for them.
        Assert.Equal(middle, Assert.Single(test.Shell.Images.Items).FilePath, ignoreCase: true);
    }

    [Fact]
    public async Task CopiesThePackUriXamlColourAndPicture()
    {
        await using var test = new ShellTestContext();
        var projectPath = Path.GetFullPath(await test.CreateFileAsync("Controls/Controls.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"));
        var asset = await WriteAsync(test, "Controls/Assets/logo.png", Png(2, 2, Color.FromArgb(128, 255, 128, 0)));
        test.Shell.Projects.Add(new WorkspaceProject("controls", "Controls", projectPath, "net10.0-windows", null, false, [new WorkspaceFile(asset, "logo.png", "Resource")], "Company.Controls"));
        await LookAtPictureAsync(test, asset);
        var quickLook = test.Shell.QuickLook;
        var windows = new FakeQuickLookDesktop();
        quickLook.Windows = windows;

        quickLook.CopyPackUriCommand.Execute(null);
        quickLook.CopyXamlCommand.Execute(null);
        quickLook.PointAt(1, 0, Color.FromArgb(128, 255, 128, 0));
        quickLook.CopyColorCommand.Execute(null);
        quickLook.CopyImageCommand.Execute(null);
        quickLook.OpenInDefaultAppCommand.Execute(null);
        quickLook.ShowInFolderCommand.Execute(null);

        Assert.Equal(["pack://application:,,,/Company.Controls;component/Assets/logo.png", "<Image Source=\"pack://application:,,,/Company.Controls;component/Assets/logo.png\" />", "#80FF8000"], test.Desktop.Copied);
        Assert.Equal("x 1, y 0", quickLook.PointerText);
        Assert.Same(quickLook.Image, Assert.Single(windows.Images));
        Assert.Equal([asset], windows.Opened);
        Assert.Equal([asset], test.Desktop.Revealed);
    }

    [Fact]
    public async Task AFileOutsideTheProjectsHasNoPackUri()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "loose.png", Png(1, 1, Colors.Red));
        await LookAtPictureAsync(test, path);

        test.Shell.QuickLook.CopyPackUriCommand.Execute(null);

        Assert.Empty(test.Desktop.Copied);
        Assert.Contains("not an evaluated project item", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APictureThatDoesNotDecodeSaysSo()
    {
        await using var test = new ShellTestContext();
        var path = await WriteAsync(test, "broken.png", Encoding.ASCII.GetBytes("this is not a picture"));

        await LookAtPictureAsync(test, path);

        var quickLook = test.Shell.QuickLook;
        Assert.True(quickLook.IsOpen);
        Assert.True(quickLook.HasMessage);
        Assert.StartsWith("This picture could not be decoded", quickLook.Message, StringComparison.Ordinal);
        Assert.Empty(quickLook.Frames);
    }

    [Fact]
    public async Task AMissingFileKeepsTheOldMessage()
    {
        await using var test = new ShellTestContext();

        await test.Shell.OpenDocumentAsync(Path.Combine(test.Root, "gone.dll"));

        Assert.False(test.Shell.QuickLook.IsOpen);
        Assert.Equal("Manage binary assets through WPF Explorer; this file is not editable source text", test.Shell.Status);
    }
}
