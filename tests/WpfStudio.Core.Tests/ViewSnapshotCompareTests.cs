using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;
using Xunit.Abstractions;

namespace WpfStudio.Core.Tests;

public sealed class ViewSnapshotCompareTests(ITestOutputHelper output)
{
    private static SnapshotImage White(int width = 64, int height = 48) => SnapshotImage.Filled(width, height, 255, 255, 255);

    private static SnapshotImage Copy(SnapshotImage image) => new(image.Width, image.Height, (byte[])image.Pixels.Clone());

    private static void Paint(SnapshotImage image, int left, int top, int width, int height, byte blue, byte green, byte red, byte alpha = 255)
    {
        for (int y = top; y < top + height; y++)
            for (int x = left; x < left + width; x++)
            {
                int offset = (y * image.Width + x) * 4;
                image.Pixels[offset] = blue;
                image.Pixels[offset + 1] = green;
                image.Pixels[offset + 2] = red;
                image.Pixels[offset + 3] = alpha;
            }
    }

    [Fact]
    public void IdenticalPicturesAreUnchangedWithNoRegionsAndNoMask()
    {
        var approved = White();
        Paint(approved, 10, 10, 20, 8, 40, 80, 160);
        var result = SnapshotComparer.Compare(approved, Copy(approved));
        Assert.Equal(SnapshotDifference.Unchanged, result.Difference);
        Assert.Equal(0, result.ChangedPixels);
        Assert.Equal(64 * 48, result.TotalPixels);
        Assert.Empty(result.Regions);
        Assert.Null(result.Mask);
        Assert.Equal("Unchanged", result.Describe(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void EachChannelMayMoveByTheToleranceAndNoFurther()
    {
        var approved = SnapshotImage.Filled(16, 16, 100, 100, 100);
        var within = SnapshotImage.Filled(16, 16, 108, 92, 108, 247);
        Assert.True(SnapshotComparer.Compare(approved, within).IsUnchanged);
        var beyond = SnapshotImage.Filled(16, 16, 100, 100, 109);
        var result = SnapshotComparer.Compare(approved, beyond);
        Assert.Equal(SnapshotDifference.Changed, result.Difference);
        Assert.Equal(256, result.ChangedPixels);
        Assert.Equal(100, result.ChangedPercent);
        Assert.True(SnapshotComparer.Compare(approved, beyond, new() { ChannelTolerance = 9 }).IsUnchanged);
    }

    [Fact]
    public void AnEdgeDrawnOnePixelOverIsAllowedAsAntiAliasingButCountedWithoutTheAllowance()
    {
        // A grey anti-aliased edge between black and white lands one column later.
        var approved = White(32, 16);
        var current = White(32, 16);
        Paint(approved, 0, 0, 10, 16, 0, 0, 0);
        Paint(approved, 10, 0, 1, 16, 128, 128, 128);
        Paint(current, 0, 0, 11, 16, 0, 0, 0);
        Paint(current, 11, 0, 1, 16, 128, 128, 128);
        Assert.True(SnapshotComparer.Compare(approved, current).IsUnchanged);
        var strict = SnapshotComparer.Compare(approved, current, new() { AntiAliasingAllowance = false });
        Assert.Equal(SnapshotDifference.Changed, strict.Difference);
        Assert.Equal(32, strict.ChangedPixels);
        Assert.Equal([new SnapshotRegion(10, 0, 2, 16)], strict.Regions);
    }

    [Fact]
    public void ANewColourIsNotAllowedAsAntiAliasingEvenBesideAnEdge()
    {
        var approved = White(32, 16);
        var current = White(32, 16);
        Paint(approved, 4, 4, 8, 8, 0, 0, 0);
        Paint(current, 4, 4, 8, 8, 0, 0, 200);
        var result = SnapshotComparer.Compare(approved, current);
        Assert.Equal(SnapshotDifference.Changed, result.Difference);
        Assert.Equal(64, result.ChangedPixels);
        Assert.Equal([new SnapshotRegion(4, 4, 8, 8)], result.Regions);
    }

    [Fact]
    public void AChangedRectangleIsOneRegionWithItsPixelsInTheMask()
    {
        var approved = White();
        var current = White();
        Paint(current, 20, 5, 7, 3, 0, 0, 255);
        var result = SnapshotComparer.Compare(approved, current);
        Assert.Equal(21, result.ChangedPixels);
        Assert.Equal(21 * 100d / (64 * 48), result.ChangedPercent, 6);
        Assert.Equal([new SnapshotRegion(20, 5, 7, 3)], result.Regions);
        var mask = Assert.IsType<byte[]>(result.Mask);
        Assert.Equal(21, mask.Count(value => value == 1));
        Assert.Equal(1, mask[5 * 64 + 20]);
        Assert.Equal(0, mask[5 * 64 + 19]);
        Assert.Equal(1, mask[7 * 64 + 26]);
        Assert.Equal(0, mask[8 * 64 + 26]);
        Assert.Null(SnapshotComparer.Compare(approved, current, keepMask: false).Mask);
        Assert.Equal("Changed: 0.68% of pixels in 1 region", result.Describe(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CloseRegionsMergeAndDistantOnesStaySeparateInReadingOrder()
    {
        var approved = White(200, 100);
        var current = White(200, 100);
        Paint(current, 150, 60, 4, 4, 0, 0, 0);   // far away, lower
        Paint(current, 10, 10, 4, 4, 0, 0, 0);
        Paint(current, 19, 10, 4, 4, 0, 0, 0);    // a 5-pixel gap: one region with the one before
        Paint(current, 120, 10, 4, 4, 0, 0, 0);   // far to the right
        var result = SnapshotComparer.Compare(approved, current);
        Assert.Equal([new SnapshotRegion(10, 10, 13, 4), new SnapshotRegion(120, 10, 4, 4), new SnapshotRegion(150, 60, 4, 4)], result.Regions);
        Assert.Equal("Changed: 0.32% of pixels in 3 regions", result.Describe(CultureInfo.InvariantCulture));
        var apart = SnapshotComparer.Compare(approved, current, new() { RegionMergeDistance = 2 });
        Assert.Equal(4, apart.Regions.Count);
    }

    [Fact]
    public void ADifferentSizeIsReportedAsSuchWithoutComparingPixels()
    {
        var result = SnapshotComparer.Compare(White(64, 48), White(80, 48));
        Assert.Equal(SnapshotDifference.SizeChanged, result.Difference);
        Assert.False(result.IsUnchanged);
        Assert.Equal(100, result.ChangedPercent);
        Assert.Empty(result.Regions);
        Assert.Equal("Size changed from 64 × 48 to 80 × 48", result.Describe(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AFewChangedPixelsCanBeAllowed()
    {
        var current = White();
        Paint(current, 1, 1, 2, 2, 0, 0, 0);
        Assert.True(SnapshotComparer.Compare(White(), current, new() { MaxChangedPixels = 4 }).IsUnchanged);
        Assert.False(SnapshotComparer.Compare(White(), current, new() { MaxChangedPixels = 3 }).IsUnchanged);
    }

    [Fact]
    public void ComparesAFullHdPictureQuickly()
    {
        var approved = SnapshotImage.Filled(1920, 1080, 240, 240, 240);
        for (int y = 0; y < 1080; y += 40) Paint(approved, 0, y, 1920, 1, 30, 30, 30);
        var unchanged = Copy(approved);
        var changed = Copy(approved);
        Paint(changed, 300, 200, 400, 120, 0, 0, 255);
        for (int i = 0; i < 3; i++)
        {
            SnapshotComparer.Compare(approved, unchanged);
            SnapshotComparer.Compare(approved, changed);
        }

        var watch = Stopwatch.StartNew();
        const int rounds = 20;
        for (int i = 0; i < rounds; i++) Assert.True(SnapshotComparer.Compare(approved, unchanged).IsUnchanged);
        double same = watch.Elapsed.TotalMilliseconds / rounds;
        watch.Restart();
        SnapshotComparison? result = null;
        for (int i = 0; i < rounds; i++) result = SnapshotComparer.Compare(approved, changed);
        double different = watch.Elapsed.TotalMilliseconds / rounds;
        Assert.Equal(400 * 120, result!.ChangedPixels);
        Assert.Equal([new SnapshotRegion(300, 200, 400, 120)], result.Regions);
        // Recorded in VALIDATION.md; not asserted, since a shared test machine's speed is not the product's.
        output.WriteLine($"1920 × 1080 unchanged: {same:0.00} ms; with a 400 × 120 change: {different:0.00} ms");
    }

    [Fact]
    public void PngRoundTripKeepsEveryPixelAndTheSameBytes()
    {
        var image = new SnapshotImage(5, 3, Enumerable.Range(0, 60).Select(value => (byte)(value * 17 % 256)).ToArray());
        var png = SnapshotPng.Encode(image);
        Assert.Equal(png, SnapshotPng.Encode(image));
        var decoded = SnapshotPng.Decode(png);
        Assert.Equal((5, 3), (decoded.Width, decoded.Height));
        Assert.Equal(image.Pixels, decoded.Pixels);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(2)]
    [InlineData(0)]
    [InlineData(4)]
    public void PngWithEveryRowFilterDecodes(int colorType)
    {
        int width = 7, height = 6, channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
        var samples = new byte[height][];
        for (int y = 0; y < height; y++) samples[y] = Enumerable.Range(0, width * channels).Select(i => (byte)((i * 31 + y * 57) % 256)).ToArray();
        var png = FilteredPng(width, height, colorType, channels, samples);
        var decoded = SnapshotPng.Decode(png);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                var s = samples[y];
                (byte r, byte g, byte b, byte a) expected = colorType switch
                {
                    0 => (s[x], s[x], s[x], 255),
                    4 => (s[x * 2], s[x * 2], s[x * 2], s[x * 2 + 1]),
                    2 => (s[x * 3], s[x * 3 + 1], s[x * 3 + 2], 255),
                    _ => (s[x * 4], s[x * 4 + 1], s[x * 4 + 2], s[x * 4 + 3]),
                };
                Assert.Equal(expected, (decoded.Pixels[offset + 2], decoded.Pixels[offset + 1], decoded.Pixels[offset], decoded.Pixels[offset + 3]));
            }
    }

    [Fact]
    public void ADamagedOrUnsupportedPngIsReportedNotGuessed()
    {
        Assert.Throws<InvalidDataException>(() => SnapshotPng.Decode("not a picture"u8));
        var png = SnapshotPng.Encode(White(4, 4));
        Assert.Throws<InvalidDataException>(() => SnapshotPng.Decode(png.AsSpan(0, png.Length - 20)));
        var sixteenBit = (byte[])png.Clone();
        sixteenBit[8 + 8 + 8] = 16; // IHDR bit depth
        Assert.Throws<InvalidDataException>(() => SnapshotPng.Decode(sixteenBit));
    }

    // Builds a PNG whose rows use filters None, Sub, Up, Average and Paeth in turn, as WPF's encoder chooses them per row.
    private static byte[] FilteredPng(int width, int height, int colorType, int channels, byte[][] rows)
    {
        int rowBytes = width * channels;
        var raw = new byte[(rowBytes + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int filter = y % 5, start = y * (rowBytes + 1);
            raw[start] = (byte)filter;
            for (int i = 0; i < rowBytes; i++)
            {
                int left = i >= channels ? rows[y][i - channels] : 0, up = y > 0 ? rows[y - 1][i] : 0, upLeft = y > 0 && i >= channels ? rows[y - 1][i - channels] : 0;
                int predicted = filter switch
                {
                    1 => left, 2 => up, 3 => (left + up) / 2,
                    4 => Math.Abs(left + up - upLeft - left) <= Math.Abs(left + up - upLeft - up) && Math.Abs(left + up - upLeft - left) <= Math.Abs(left + up - upLeft - upLeft) ? left
                        : Math.Abs(left + up - upLeft - up) <= Math.Abs(left + up - upLeft - upLeft) ? up : upLeft,
                    _ => 0,
                };
                raw[start + 1 + i] = (byte)(rows[y][i] - predicted);
            }
        }
        using var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(raw);
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = (byte)colorType;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", deflated.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();

        static void Chunk(Stream stream, string type, byte[] data)
        {
            var number = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            stream.Write(number);
            stream.Write(Encoding.ASCII.GetBytes(type));
            stream.Write(data);
            stream.Write(new byte[4]); // The reader does not need the checksum; zlib checks the data.
        }
    }
}

public sealed class ViewSnapshotIndexTests
{
    private static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", "snapshots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static SnapshotSettings Settings(string scenario = "Default") => new(scenario, 960, 640);

    [Fact]
    public void TheIndexRoundTripsAndIsWrittenTheSameWayWhateverTheOrder()
    {
        var when = new DateTimeOffset(2026, 12, 17, 9, 30, 5, TimeSpan.FromHours(2));
        SnapshotEntry[] entries =
        [
            new("Views/Orders View.xaml", "Views/Orders View/Empty list.png", new("Empty list", 800.5, 600, true, PreviewMode.Compiled, "Shop.Views.OrdersView", null, false, false), when, "0123456789abcdef0123456789abcdef01234567"),
            new("MainWindow.xaml", "MainWindow/Default.png", Settings()),
            new("Views/Orders View.xaml", "Views/Orders View/Default.png", Settings(), when),
            new("Views/Ä/Ünïcode.xaml", "Views/Ä/Ünïcode/Grüße.png", Settings("Grüße")),
        ];
        var forward = SnapshotIndex.Create(entries).ToJson();
        var backward = SnapshotIndex.Create(entries.Reverse()).ToJson();
        Assert.Equal(forward, backward);
        string text = Encoding.UTF8.GetString(forward);
        Assert.DoesNotContain("\r", text);
        Assert.DoesNotContain("\\", text);
        Assert.EndsWith("}\n", text);
        Assert.Contains("\"approved\": \"2026-12-17T07:30:05Z\"", text);
        Assert.Contains("Grüße", text);
        Assert.True(text.IndexOf("MainWindow.xaml", StringComparison.Ordinal) < text.IndexOf("Orders View.xaml", StringComparison.Ordinal));
        Assert.True(text.IndexOf("\"Default\"", text.IndexOf("Orders View.xaml", StringComparison.Ordinal), StringComparison.Ordinal)
            < text.IndexOf("\"Empty list\"", StringComparison.Ordinal));

        var parsed = SnapshotIndex.Parse(forward);
        Assert.Equal(SnapshotIndex.Create(entries).Entries.Select(entry => entry with { Approved = entry.Approved?.ToUniversalTime() }), parsed.Entries);
        Assert.Equal(forward, parsed.ToJson());
        Assert.Equal("Views/Orders View/Empty list.png", parsed.Find("views/orders view.xaml", "Empty list")!.File);
        Assert.Null(parsed.Find("Views/Orders View.xaml", "empty list"));
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("Views/../../outside.png")]
    [InlineData("/etc/outside.png")]
    [InlineData("C:/outside.png")]
    [InlineData("\\\\server\\share\\outside.png")]
    public void AnIndexThatPointsOutsideItsFolderIsRefused(string file)
    {
        var json = Encoding.UTF8.GetBytes($$"""{ "version": 1, "snapshots": [ { "view": "A.xaml", "scenario": "Default", "file": {{System.Text.Json.JsonSerializer.Serialize(file)}}, "width": 10, "height": 10 } ] }""");
        var error = Assert.Throws<InvalidDataException>(() => SnapshotIndex.Parse(json));
        Assert.Contains("inside the snapshot folder", error.Message);
    }

    [Fact]
    public void ADamagedIndexSaysHowToFixIt()
    {
        Assert.Contains("Fix the file or delete it", Assert.Throws<InvalidDataException>(() => SnapshotIndex.Parse("{ not json"u8)).Message);
        Assert.Contains("version must be 1", Assert.Throws<InvalidDataException>(() => SnapshotIndex.Parse("""{ "version": 2, "snapshots": [] }"""u8)).Message);
    }

    [Theory]
    [InlineData("Default", "Default")]
    [InlineData("Empty list", "Empty list")]
    [InlineData("Grüße", "Grüße")]
    [InlineData("Loading / error?", "Loading _ error_-")]
    [InlineData("a:b", "a_b-")]
    [InlineData("CON", "_CON-")]
    [InlineData("nul.txt", "_nul.txt-")]
    [InlineData("Trailing dot.", "Trailing dot-")]
    [InlineData("   ", "_-")]
    [InlineData("tab\there", "tab_here-")]
    public void ScenarioNamesBecomeSafeFileNamesOnEverySystem(string scenario, string expectedStart)
    {
        string stem = SnapshotNaming.ScenarioStem(scenario);
        if (expectedStart.EndsWith('-'))
        {
            Assert.StartsWith(expectedStart, stem);
            Assert.Equal(expectedStart.Length + 8, stem.Length);
        }
        else Assert.Equal(expectedStart, stem);
        Assert.Equal(stem, SnapshotNaming.ScenarioStem(scenario));
        Assert.DoesNotContain(stem, character => character < 32 || "<>:\"/\\|?*".Contains(character));
    }

    [Fact]
    public void UnsafeNamesThatLookAlikeGetDifferentFilesAndCaseTwinsDoToo()
    {
        Assert.NotEqual(SnapshotNaming.ScenarioStem("a:b"), SnapshotNaming.ScenarioStem("a?b"));
        Assert.Equal(80, SnapshotNaming.ScenarioStem(new string('x', 200))[..80].Length);
        Assert.Equal("Views/OrdersView", SnapshotNaming.ViewFolder("Views/OrdersView.xaml"));
        Assert.Equal("Views/a_b", SnapshotNaming.ViewFolder("Views\\a?b.XAML"));
        Assert.Equal("Views/OrdersView.xaml", SnapshotNaming.RelativeView(Path.Combine(Path.GetTempPath(), "Shop"), Path.Combine(Path.GetTempPath(), "Shop", "Views", "OrdersView.xaml")));
        Assert.Equal("Linked.xaml", SnapshotNaming.RelativeView(Path.Combine(Path.GetTempPath(), "Shop"), Path.Combine(Path.GetTempPath(), "Shared", "Linked.xaml")));

        var existing = new[] { new SnapshotEntry("Views/OrdersView.xaml", "Views/OrdersView/Empty.png", Settings("Empty")) };
        Assert.Equal("Views/OrdersView/Empty.png", SnapshotNaming.FileFor("Views/OrdersView.xaml", "Empty", existing));
        string twin = SnapshotNaming.FileFor("Views/OrdersView.xaml", "empty", existing);
        Assert.StartsWith("Views/OrdersView/empty-", twin);
        Assert.EndsWith(".png", twin);
    }

    [Fact]
    public void FoldersFollowTheChosenLocation()
    {
        string root = Path.Combine(Path.GetTempPath(), "Shop");
        string project = Path.Combine(root, "src", "Shop.App");
        string tests = Path.Combine(root, "tests", "Shop.App");
        string data = Path.Combine(root, "data");
        Assert.Equal(Path.Combine(project, "Snapshots"), SnapshotFolders.Resolve(SnapshotLocation.ProjectFolder, project, root, data, null));
        Assert.Equal(Path.Combine(root, "Snapshots", "src", "Shop.App"), SnapshotFolders.Resolve(SnapshotLocation.SolutionFolder, project, root, data, null));
        Assert.Equal(Path.Combine(root, "Snapshots", "tests", "Shop.App"), SnapshotFolders.Resolve(SnapshotLocation.SolutionFolder, tests, root, data, null));
        Assert.Equal(Path.Combine(root, "Snapshots", "Shop"), SnapshotFolders.Resolve(SnapshotLocation.SolutionFolder, root, root, data, null));
        Assert.Equal(Path.Combine(root, "Snapshots", "Elsewhere"), SnapshotFolders.Resolve(SnapshotLocation.SolutionFolder, Path.Combine(Path.GetTempPath(), "Elsewhere"), root, data, null));
        string kept = SnapshotFolders.Resolve(SnapshotLocation.DataFolder, project, root, data, Path.Combine(root, "Shop.sln"));
        Assert.StartsWith(Path.Combine(data, "view-snapshots") + Path.DirectorySeparatorChar, kept);
        Assert.EndsWith(Path.Combine("src", "Shop.App"), kept);
        Assert.Equal(kept, SnapshotFolders.Resolve(SnapshotLocation.DataFolder, project, root, data, Path.Combine(root, "Shop.sln")));
        Assert.NotEqual(kept, SnapshotFolders.Resolve(SnapshotLocation.DataFolder, project, root, data, Path.Combine(root, "Other.sln")));
    }

    [Fact]
    public async Task ApprovingWritesThePictureAndAnIndexWithRelativeForwardSlashPaths()
    {
        string folder = Path.Combine(NewDirectory(), "Snapshots");
        var store = new SnapshotStore(folder);
        var picture = SnapshotPng.Encode(SnapshotImage.Filled(8, 8, 10, 20, 30));
        var when = new DateTimeOffset(2026, 12, 17, 10, 0, 0, 123, TimeSpan.Zero);
        var entry = await store.ApproveAsync("Views\\OrdersView.xaml", Settings("Empty / loading"), picture, when, "abc");
        Assert.Equal("Views/OrdersView.xaml", entry.View);
        Assert.StartsWith("Views/OrdersView/Empty _ loading-", entry.File);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero), entry.Approved);
        Assert.Equal(picture, await File.ReadAllBytesAsync(Path.Combine(folder, entry.File)));
        Assert.Equal(picture, await store.ReadAsync(entry));
        var index = await store.LoadAsync();
        Assert.Equal([entry], index.Entries);
        Assert.Equal(["Views", SnapshotIndex.FileName], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // Approving again keeps the same file and replaces the entry.
        var second = SnapshotPng.Encode(SnapshotImage.Filled(8, 8, 90, 20, 30));
        var replaced = await store.ApproveAsync("Views/OrdersView.xaml", Settings("Empty / loading") with { Width = 500 }, second, when.AddDays(1), null);
        Assert.Equal(entry.File, replaced.File);
        Assert.Equal(second, await store.ReadAsync(replaced));
        var reread = await store.LoadAsync();
        Assert.Equal(500, Assert.Single(reread.Entries).Settings.Width);
        Assert.Null(Assert.Single(reread.Entries).Commit);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task OverlappingApprovalsKeepEveryEntry()
    {
        var store = new SnapshotStore(Path.Combine(NewDirectory(), "Snapshots"));
        var picture = SnapshotPng.Encode(SnapshotImage.Filled(4, 4, 1, 2, 3));
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => store.ApproveAsync($"View{i % 3}.xaml", Settings($"Scenario {i}"), picture, DateTimeOffset.UnixEpoch, null)));
        Assert.Equal(12, (await store.LoadAsync()).Entries.Count);
    }

    [Fact]
    public async Task EvaluateTellsUnchangedChangedNewAndFailedApart()
    {
        var store = new SnapshotStore(Path.Combine(NewDirectory(), "Snapshots"));
        var image = SnapshotImage.Filled(40, 30, 200, 200, 200);
        var approvedPng = SnapshotPng.Encode(image);
        var entry = await store.ApproveAsync("A.xaml", Settings(), approvedPng, DateTimeOffset.UnixEpoch, null);
        var approved = await store.ReadAsync(entry);

        Assert.Equal(SnapshotStatus.Unchanged, SnapshotOutcome.Evaluate(approved, SnapshotPng.Encode(image)).Status);
        var recoloured = new SnapshotImage(40, 30, (byte[])image.Pixels.Clone());
        for (int i = 0; i < 4 * 40 * 5; i += 4) recoloured.Pixels[i] = 0;
        var changed = SnapshotOutcome.Evaluate(approved, SnapshotPng.Encode(recoloured), keepMask: true, culture: CultureInfo.InvariantCulture);
        Assert.Equal(SnapshotStatus.Changed, changed.Status);
        Assert.Equal([new SnapshotRegion(0, 0, 40, 5)], changed.Comparison!.Regions);
        Assert.NotNull(changed.Comparison.Mask);
        Assert.Equal("Changed: 16.67% of pixels in 1 region", changed.Message);
        Assert.Equal(SnapshotStatus.New, SnapshotOutcome.Evaluate(null, approvedPng).Status);
        Assert.Equal(SnapshotStatus.Failed, SnapshotOutcome.Evaluate(approved, null).Status);
        Assert.Equal(SnapshotStatus.Failed, SnapshotOutcome.Evaluate("broken"u8.ToArray(), approvedPng).Status);
        Assert.Equal(SnapshotStatus.Changed, SnapshotOutcome.Evaluate(approved, SnapshotPng.Encode(SnapshotImage.Filled(41, 30, 200, 200, 200))).Status);

        File.Delete(store.PathOf(entry));
        Assert.Null(await store.ReadAsync(entry));
    }

    [Fact]
    public void TheApprovingCommitIsReadFromTheRepositoryFiles()
    {
        string sha = "0123456789abcdef0123456789abcdef01234567", other = "89abcdef0123456789abcdef0123456789abcdef";
        string repository = NewDirectory();
        string git = Path.Combine(repository, ".git");
        string nested = Path.Combine(repository, "src", "App");
        Directory.CreateDirectory(Path.Combine(git, "refs", "heads", "feature"));
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/feature/one\n");
        File.WriteAllText(Path.Combine(git, "refs", "heads", "feature", "one"), sha + "\n");
        Assert.Equal(sha, SnapshotGitHead.Read(nested));

        File.Delete(Path.Combine(git, "refs", "heads", "feature", "one"));
        File.WriteAllText(Path.Combine(git, "packed-refs"), $"# pack-refs with: peeled\n{other} refs/heads/feature/one\n^{sha}\n");
        Assert.Equal(other, SnapshotGitHead.Read(nested));

        File.WriteAllText(Path.Combine(git, "HEAD"), sha.ToUpperInvariant() + "\n");
        Assert.Equal(sha, SnapshotGitHead.Read(nested));

        // A worktree: a .git file naming its folder, which names the shared one.
        string worktree = NewDirectory();
        string worktreeGit = Path.Combine(git, "worktrees", "other");
        Directory.CreateDirectory(worktreeGit);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + worktreeGit + "\n");
        File.WriteAllText(Path.Combine(worktreeGit, "HEAD"), "ref: refs/heads/feature/one\n");
        File.WriteAllText(Path.Combine(worktreeGit, "commondir"), "../..\n");
        Assert.Equal(other, SnapshotGitHead.Read(worktree));

        Assert.Null(SnapshotGitHead.Read(Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "WpfStudio-no-such-folder-" + Guid.NewGuid().ToString("N"))));
    }
}
