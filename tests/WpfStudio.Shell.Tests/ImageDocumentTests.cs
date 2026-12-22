using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

public sealed class ImageDocumentTests
{
    private static readonly Color Red = Color.FromRgb(200, 30, 30), Blue = Color.FromRgb(30, 60, 200);

    [Theory]
    [InlineData("a.png", "PNG", 32)]
    [InlineData("a.bmp", "BMP", 32)]
    [InlineData("a.jpg", "JPEG", 24)]
    [InlineData("a.tif", "TIFF", 32)]
    public async Task AnImageOpensInATabOfItsOwn(string name, string format, int bits)
    {
        await using var test = new ShellTestContext();
        var path = WriteImage(test, name, 40, 30);
        await test.Shell.OpenDocumentAsync(path);

        var image = Assert.IsType<ImageDocumentViewModel>(test.Shell.ActiveTab);
        Assert.Equal((path, name, ""), (image.FilePath, image.Title, image.Error));
        Assert.Equal((40, 30), (image.Image!.PixelWidth, image.Image.PixelHeight));
        Assert.True(image.Image.IsFrozen);
        Assert.StartsWith($"40 × 30 · {bits}-bit {format}", image.Details, StringComparison.Ordinal);
        Assert.False(image.HasFrames);
        Assert.Null(test.Shell.ActiveDocument);
        Assert.Empty(test.Shell.Documents);
        Assert.True(test.Shell.HasDocuments);
        Assert.False(test.Shell.IsWelcomeVisible);
        Assert.False(test.Shell.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpeningAnImageAgainReturnsToItsTab()
    {
        await using var test = new ShellTestContext();
        string image = WriteImage(test, "a.png"), code = await test.CreateFileAsync("A.cs", "class A { }");
        await test.Shell.OpenDocumentAsync(image);
        await test.Shell.OpenDocumentAsync(code);
        Assert.Null(test.Shell.Images.Active);
        Assert.Same(test.Shell.ActiveDocument, test.Shell.ActiveTab);

        await test.Shell.OpenDocumentAsync(image.ToUpperInvariant());
        Assert.Same(Assert.Single(test.Shell.Images.Items), test.Shell.ActiveTab);
        Assert.Null(test.Shell.ActiveDocument);
    }

    [Fact]
    public async Task ClosingAnImageReturnsToTheFileBeforeIt()
    {
        await using var test = new ShellTestContext();
        string first = await test.CreateFileAsync("A.cs", "class A { }"), second = await test.CreateFileAsync("B.cs", "class B { }"), image = WriteImage(test, "a.png");
        foreach (var path in new[] { second, first, image }) await test.Shell.OpenDocumentAsync(path);
        Assert.Equal([second, first, image], test.Shell.OpenTabs.Select(tab => tab.ContentId));

        test.Shell.CloseImage(test.Shell.Images.Active!);
        Assert.Equal(first, test.Shell.ActiveDocument!.State.Path);
        Assert.Empty(test.Shell.Images.Items);
        Assert.Equal([second, first], test.Shell.OpenTabs.Select(tab => tab.ContentId));
    }

    [Fact]
    public async Task TheCommandsThatCloseTabsCountImages()
    {
        await using var test = new ShellTestContext();
        string code = await test.CreateFileAsync("A.cs", "class A { }"), a = WriteImage(test, "a.png"), b = WriteImage(test, "b.png");
        foreach (var path in new[] { code, a, b }) await test.Shell.OpenDocumentAsync(path);

        await test.Shell.CloseOtherDocumentsCommand.ExecuteAsync(null);
        Assert.Equal(b, Assert.Single(test.Shell.OpenTabs).ContentId);
        Assert.Equal(b, test.Shell.ActiveTab!.ContentId);

        await test.Shell.OpenDocumentAsync(code);
        test.Shell.ActiveDocument!.State.Content = "class Edited { }";
        await test.Shell.CloseSavedDocumentsCommand.ExecuteAsync(null);
        Assert.Equal(code, Assert.Single(test.Shell.OpenTabs).ContentId);

        test.Shell.ActiveDocument!.State.Content = "class A { }";
        foreach (var path in new[] { a, await test.CreateFileAsync("B.cs", "class B { }"), b, await test.CreateFileAsync("C.cs", "class C { }") }) await test.Shell.OpenDocumentAsync(path);
        Assert.Equal(5, test.Shell.OpenTabs.Count);
        await test.Shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        Assert.Empty(test.Shell.OpenTabs);
        Assert.Equal("Closed 5 tabs", test.Shell.Status);
        Assert.Null(test.Shell.ActiveTab);
        Assert.False(test.Shell.HasDocuments);
    }

    [Fact]
    public async Task AnImageIsPinnedAndReopenedLikeAnyTab()
    {
        await using var test = new ShellTestContext();
        string code = Path.GetFullPath(await test.CreateFileAsync("A.cs", "class A { }")), a = WriteImage(test, "a.png"), b = WriteImage(test, "b.png");
        foreach (var path in new[] { code, a, b }) await test.Shell.OpenDocumentAsync(path);

        // From the menu of its tab, while another is in front.
        await test.Shell.TogglePinTabCommand.ExecuteAsync(test.Shell.Images.Find(a));
        Assert.Equal("Pinned a.png", test.Shell.Status);
        Assert.Equal([a, code, b], test.Shell.OpenTabs.Select(tab => tab.ContentId));
        await test.Shell.CloseDocumentsToRightCommand.ExecuteAsync(test.Shell.Documents[0]);
        Assert.Equal([a, code], test.Shell.OpenTabs.Select(tab => tab.ContentId));
        await test.Shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        Assert.Equal(a, Assert.Single(test.Shell.OpenTabs).ContentId);
        await test.Shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        Assert.StartsWith("Pinned tabs stay open", test.Shell.Status, StringComparison.Ordinal);

        test.Shell.CloseImage(test.Shell.Images.Find(a)!);
        Assert.Empty(test.Shell.OpenTabs);
        foreach (var (path, pinned) in new[] { (a, true), (code, false), (b, false) })
        {
            await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
            Assert.Equal((path, pinned), (test.Shell.ActiveTab!.ContentId, test.Shell.ActiveTab.IsPinned));
        }
        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        Assert.Equal("No closed tab to reopen", test.Shell.Status);

        test.Shell.CopyTabPathCommand.Execute(null);
        test.Shell.RevealTabCommand.Execute(test.Shell.Images.Find(a));
        Assert.Equal(b, Assert.Single(test.Desktop.Copied));
        Assert.Equal(a, Assert.Single(test.Desktop.Revealed));
    }

    [Fact]
    public async Task AnImageFollowsItsRenamedFileAndClosesWithADeletedOne()
    {
        await using var test = new ShellTestContext();
        var host = (ISolutionExplorerFileHost)test.Shell;
        string code = await test.CreateFileAsync("A.cs", "class A { }"), a = WriteImage(test, "a.png"), b = WriteImage(test, "b.png", 20, 20), moved = Path.Combine(test.Root, "moved.png");
        foreach (var path in new[] { code, a, b }) await test.Shell.OpenDocumentAsync(path);

        File.Move(a, moved);
        await host.FollowMovesAsync([new FileMove(a, moved, false)]);
        Assert.Equal([b, moved], test.Shell.Images.Items.Select(image => image.FilePath));
        Assert.Equal(b, test.Shell.ActiveTab!.ContentId);

        File.Move(b, a);
        await host.FollowMovesAsync([new FileMove(b, a, false)]);
        Assert.Equal(a, test.Shell.ActiveTab.ContentId);
        Assert.Equal(20, test.Shell.Images.Active!.Image!.PixelWidth);

        await host.CloseDocumentsAsync([a]);
        Assert.Equal(moved, Assert.Single(test.Shell.Images.Items).FilePath);
        await host.CloseDocumentsAsync([test.Root]);
        Assert.Empty(test.Shell.OpenTabs);
    }

    [Fact]
    public async Task ABrokenImageSaysWhatIsWrongInItsTab()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("notes.png", "this is no picture"));
        var image = test.Shell.Images.Active!;
        Assert.False(image.HasImage);
        Assert.NotEmpty(image.Error);
        Assert.Equal("", image.Details);

        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("empty.png", ""));
        Assert.Equal("The file is empty.", test.Shell.Images.Active!.Error);
    }

    [Fact]
    public async Task AnImageFollowsItsFile()
    {
        await using var test = new ShellTestContext();
        var path = WriteImage(test, "a.png", 10, 10);
        await test.Shell.OpenDocumentAsync(path);
        var image = test.Shell.Images.Active!;
        var first = image.Image;
        await test.Shell.Images.RefreshAsync();
        Assert.Same(first, image.Image);

        WriteImage(test, "a.png", 24, 12);
        await test.Shell.Images.RefreshAsync();
        Assert.Equal((24, 12), (image.Image!.PixelWidth, image.Image.PixelHeight));

        // What was read last stays on show when the file goes, and the file's return is noticed.
        File.Delete(path);
        await test.Shell.Images.RefreshAsync();
        Assert.True(image.IsMissing);
        Assert.True(image.HasImage);
        WriteImage(test, "a.png", 8, 8);
        await test.Shell.Images.RefreshAsync();
        Assert.False(image.IsMissing);
        Assert.Equal(8, image.Image.PixelWidth);
    }

    [Theory]
    [InlineData(1, 40, 20)]
    [InlineData(3, 40, 20)]
    [InlineData(6, 20, 40)]
    [InlineData(8, 20, 40)]
    public void APhotographIsTurnedUpright(int orientation, int width, int height)
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.Path, "photo.jpg");
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
        // Red on the left and blue on the right, as the camera stored it.
        var encoder = new JpegBitmapEncoder { QualityLevel = 100 };
        encoder.Frames.Add(BitmapFrame.Create(Halves(40, 20), null, metadata, null));
        using (var stream = File.Create(path)) encoder.Save(stream);

        var file = ImageFile.Read(path);
        var picture = file.Decode(file.Frames[0]);
        Assert.Equal((width, height), (picture.PixelWidth, picture.PixelHeight));
        // What the camera saw at the top left: the stored picture's corner that the orientation names.
        var corner = PixelAt(picture, 2, 2);
        Assert.Equal(orientation is 1 or 6, corner.R > corner.B);
    }

    [Fact]
    public async Task AnIconOffersItsSizesLargestFirst()
    {
        await using var test = new ShellTestContext();
        var path = WriteIcon(test, "app.ico", 16, 48, 32);
        await test.Shell.OpenDocumentAsync(path);
        var image = test.Shell.Images.Active!;
        Assert.Equal("", image.Error);
        Assert.True(image.HasFrames);
        Assert.Equal([48, 32, 16], image.Frames.Select(frame => frame.Width));
        Assert.Equal(48, image.Image!.PixelWidth);

        image.SelectedFrame = image.Frames[2];
        await (image.ShowFrameCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.Equal(16, image.Image!.PixelWidth);
        Assert.StartsWith("16 × 16", image.Details, StringComparison.Ordinal);

        // The size that was chosen stays chosen when the file is written again.
        WriteIcon(test, "app.ico", 16, 24);
        await test.Shell.Images.RefreshAsync();
        Assert.Equal(16, image.SelectedFrame!.Width);
        Assert.Equal(16, image.Image!.PixelWidth);
    }

    [Fact]
    public async Task AnAnimationShowsItsFirstFrameAndSaysSo()
    {
        await using var test = new ShellTestContext();
        var path = Path.Combine(test.Root, "a.gif");
        var encoder = new GifBitmapEncoder();
        for (var frame = 0; frame < 3; frame++) encoder.Frames.Add(BitmapFrame.Create(Halves(12, 12)));
        using (var stream = File.Create(path)) encoder.Save(stream);
        await test.Shell.OpenDocumentAsync(path);
        Assert.False(test.Shell.Images.Active!.HasFrames);
        Assert.Contains("first of 3 frames", test.Shell.Images.Active.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureOfImpossibleSizeIsRefusedBeforeItIsDecoded()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.Path, "a.png");
        File.WriteAllBytes(path, Encode(new PngBitmapEncoder(), Halves(4, 4)));
        var file = ImageFile.Read(path);
        Assert.Contains("too large", Assert.Throws<InvalidDataException>(() => file.Decode(file.Frames[0] with { Width = 60_000, Height = 60_000 })).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ZoomingLeavesFittingAndReturnsToIt()
    {
        var image = new ImageDocumentViewModel(@"C:\a.png");
        image.FitTo(0.4);
        Assert.Equal(0.4, image.Zoom);
        // A picture smaller than its tab is not enlarged to fill it.
        image.FitTo(5);
        Assert.Equal(1, image.Zoom);

        image.ZoomInCommand.Execute(null);
        Assert.False(image.IsFitted);
        Assert.True(image.Zoom > 1);
        var zoom = image.Zoom;
        image.FitTo(0.2);
        Assert.Equal(zoom, image.Zoom);
        image.ZoomOutCommand.Execute(null);
        Assert.Equal(1, image.Zoom);
        for (var step = 0; step < 60; step++) image.ZoomInCommand.Execute(null);
        var largest = image.Zoom;
        image.ZoomInCommand.Execute(null);
        Assert.Equal(largest, image.Zoom);

        image.FitCommand.Execute(null);
        image.FitTo(0.2);
        Assert.Equal(0.2, image.Zoom);
        image.ShowActualSizeCommand.Execute(null);
        Assert.Equal(1, image.Zoom);
    }

    [Fact]
    public async Task ABinaryFileGoesToQuickLookInsteadOfATab()
    {
        await using var test = new ShellTestContext();
        var path = Path.Combine(test.Root, "library.dll");
        await File.WriteAllBytesAsync(path, [0x4D, 0x5A, 0, 0, 1, 2]);
        await test.Shell.OpenDocumentAsync(path);
        Assert.Empty(test.Shell.OpenTabs);
        Assert.True(test.Shell.QuickLook.IsOpen);
        Assert.True(test.Shell.QuickLook.IsHex);
    }

    [Fact]
    public async Task ImagesAreRememberedWithTheSessionInTheirOrder()
    {
        await using var test = new ShellTestContext();
        string code = await test.CreateFileAsync("A.cs", "class A { }"), image = WriteImage(test, "a.png"), last = await test.CreateFileAsync("B.md", "# B");
        foreach (var path in new[] { code, image, last }) await test.Shell.OpenDocumentAsync(path);
        Assert.True(await test.Shell.TryCloseAsync());
        Assert.Equal([code, image, last], (await new WpfStudio.Core.SettingsStore(Path.Combine(test.Root, "state")).LoadAsync()).OpenDocuments);
    }

    internal static string WriteImage(ShellTestContext test, string name, int width = 12, int height = 12)
    {
        BitmapEncoder encoder = Path.GetExtension(name) switch { ".bmp" => new BmpBitmapEncoder(), ".jpg" => new JpegBitmapEncoder(), ".tif" => new TiffBitmapEncoder(), _ => new PngBitmapEncoder() };
        var path = Path.Combine(test.Root, name);
        File.WriteAllBytes(path, Encode(encoder, Halves(width, height)));
        return path;
    }

    /// <summary>An icon whose pictures are PNGs, as every tool writes them now.</summary>
    private static string WriteIcon(ShellTestContext test, string name, params int[] sizes)
    {
        var pictures = sizes.Select(size => Encode(new PngBitmapEncoder(), Halves(size, size))).ToArray();
        var path = Path.Combine(test.Root, name);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        foreach (var (size, picture) in sizes.Zip(pictures))
        {
            writer.Write((byte)size);
            writer.Write((byte)size);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(picture.Length);
            writer.Write(offset);
            offset += picture.Length;
        }
        foreach (var picture in pictures) writer.Write(picture);
        return path;
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource picture)
    {
        using var stream = new MemoryStream();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Red on the left half, blue on the right.</summary>
    private static BitmapSource Halves(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < width * height; index++)
        {
            var color = index % width < width / 2 ? Red : Blue;
            (pixels[index * 4], pixels[index * 4 + 1], pixels[index * 4 + 2], pixels[index * 4 + 3]) = (color.B, color.G, color.R, 255);
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    private static Color PixelAt(BitmapSource picture, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("WpfStudio-Images-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
