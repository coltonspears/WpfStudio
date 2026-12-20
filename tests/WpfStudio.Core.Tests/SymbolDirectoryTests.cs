namespace WpfStudio.Core.Tests;

public sealed class SymbolDirectoryTests
{
    // The full path: a temporary folder named in its short form (RUNNER~1) is spelled out by Windows when a path is made absolute.
    private static readonly string Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

    [Fact]
    public void AFolderIsKeptAsItsFullPathWithoutQuotesOrATrailingSeparator()
    {
        string expected = Path.Combine(Root, "libs");
        Assert.True(SymbolDirectories.TryNormalize($"  \"{expected}{Path.DirectorySeparatorChar}\"  ", out var directory, out var error));
        Assert.Equal(expected, directory);
        Assert.Equal("", error);

        Assert.True(SymbolDirectories.TryNormalize(Path.Combine(Root, "libs", "..", "vendor"), out directory, out _));
        Assert.Equal(Path.Combine(Root, "vendor"), directory);

        // A drive's root keeps its separator: without it the path would mean the drive's current folder.
        string drive = Path.GetPathRoot(Root)!;
        Assert.True(SymbolDirectories.TryNormalize(drive, out directory, out _));
        Assert.Equal(drive, directory);
    }

    [Theory]
    [InlineData(@"\\server\share\libs", "Network folders")]
    [InlineData("//server/share/libs", "Network folders")]
    [InlineData(@"libs\vendor", "full path")]
    [InlineData("vendor", "full path")]
    [InlineData("", "Choose a folder")]
    [InlineData("  \"\" ", "Choose a folder")]
    [InlineData(null, "Choose a folder")]
    public void AFolderThatCannotBeSearchedIsRefusedWithTheReason(string? input, string reason)
    {
        Assert.False(SymbolDirectories.TryNormalize(input, out var directory, out var error));
        Assert.Equal("", directory);
        Assert.Contains(reason, error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSearchedListKeepsItsOrderAndDropsRepeatsAndUnusableEntries()
    {
        string vendor = Path.Combine(Root, "Vendor"), shared = Path.Combine(Root, "shared");
        var searched = SymbolDirectories.Normalize(
            [vendor, null, "", "relative", @"\\server\share", shared, vendor.ToUpperInvariant() + Path.DirectorySeparatorChar, shared]);
        Assert.Equal([vendor, shared], searched);
        Assert.Empty(SymbolDirectories.Normalize(null));
    }

    [Fact]
    public void NoMoreFoldersThanTheMaximumAreSearched()
    {
        var folders = Enumerable.Range(0, SymbolDirectories.Maximum + 8).Select(index => Path.Combine(Root, "symbols", index.ToString())).ToArray();
        Assert.Equal(folders.Take(SymbolDirectories.Maximum), SymbolDirectories.Normalize(folders));
    }

    [Fact]
    public async Task SymbolDirectoriesRoundTripThroughTheSettingsFile()
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-SymbolSettings-").FullName;
        try
        {
            var store = new SettingsStore(directory);
            Assert.Empty((await store.LoadAsync()).Symbols.Directories);
            string[] folders = [Path.Combine(Root, "Vendor"), Path.Combine(Root, "shared")];
            await store.SaveAsync(new StudioSettings { Symbols = new() { Directories = [.. folders] } });
            Assert.Equal(folders, (await store.LoadAsync()).Symbols.Directories);

            // A settings file written before this setting existed has no entry for it.
            await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), """{ "Theme": "Light" }""");
            var older = await store.LoadAsync();
            Assert.Equal("Light", older.Theme);
            Assert.Empty(older.Symbols.Directories);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
