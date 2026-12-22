using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>Only files a publish wrote are recorded as its own, so "Delete existing files first" can never reach anything else.</summary>
public sealed class PublishOwnershipTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "wpfstudio-ownership", "publish");
    private static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Thursday = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    private static PublishFolderListing Listing(params PublishFileInfo[] files) => new(Folder, true, files, [], false, false, false);

    private static string[] Names(IEnumerable<PublishFileInfo> files) => [.. files.Select(file => file.RelativePath).Order(StringComparer.OrdinalIgnoreCase)];

    [Fact]
    public void AFileThatWasThereBeforeAndThePublishDidNotChangeIsNeverOwned()
    {
        var orders = new PublishFileInfo("orders.db", 4096, Monday);
        var output = PublishOwnership.Of(Listing(orders), Listing(orders, new("Shop.exe", 200, Thursday)), []);

        Assert.True(output.Known);
        Assert.Equal(["Shop.exe"], Names(output.Written));
        Assert.Equal(["orders.db"], Names(output.Others));
    }

    [Fact]
    public void AFileThePublishOverwroteIsOwned()
    {
        var before = Listing(new("Shop.exe", 200, Monday), new("Shop.dll", 50, Monday));
        var after = Listing(new("Shop.exe", 200, Thursday), new("Shop.dll", 60, Monday));

        Assert.Equal(["Shop.dll", "Shop.exe"], Names(PublishOwnership.Of(before, after, []).Written));
    }

    [Fact]
    public void AnEarlierPublishsFileStaysOwnedWhenAnIncrementalPublishSkipsIt()
    {
        var library = new PublishFileInfo(Path.Combine("runtimes", "native.dll"), 900, Monday);
        var output = PublishOwnership.Of(Listing(library), Listing(library, new("Shop.exe", 200, Thursday)), [@"runtimes\native.dll"]);

        Assert.Equal([library.RelativePath, "Shop.exe"], Names(output.Written));
        Assert.Empty(output.Others);
    }

    [Fact]
    public void AFileDeletedBetweenPublishesDropsOut()
    {
        var output = PublishOwnership.Of(Listing(new PublishFileInfo("Old.dll", 3, Monday)), Listing(new PublishFileInfo("Shop.exe", 200, Thursday)), ["Old.dll", "Shop.exe"]);

        Assert.Equal(["Shop.exe"], Names(output.Written));
        Assert.Empty(output.Others);
    }

    [Fact]
    public void AFolderThatDidNotExistBeforeIsAllThePublishs()
    {
        var output = PublishOwnership.Of(new(Folder, false, [], [], false, false, false), Listing(new("Shop.exe", 200, Thursday), new("Shop.pdb", 20, Thursday)), []);

        Assert.Equal(["Shop.exe", "Shop.pdb"], Names(output.Written));
    }

    [Fact]
    public void WithoutTheFolderAsItWasBeforeNothingNewIsOwned()
    {
        var after = Listing(new("orders.db", 4096, Monday), new("Shop.exe", 200, Thursday));

        var unread = PublishOwnership.Of(null, after, ["Shop.exe"]);
        Assert.False(unread.Known);
        Assert.Equal(["Shop.exe"], Names(unread.Written));
        Assert.Equal(["orders.db"], Names(unread.Others));

        var tooLarge = PublishOwnership.Of(Listing() with { TooLarge = true }, after, []);
        Assert.False(tooLarge.Known);
        Assert.Empty(tooLarge.Written);
    }

    [Fact]
    public void AnUnrelatedFileOwnedByNoRecordCannotBeDeletedByTheNextPublish()
    {
        // One publish into a folder that already holds orders.db, then "Delete existing files first" on the next one.
        var orders = new PublishFileInfo("orders.db", 4096, Monday);
        var output = PublishOwnership.Of(Listing(orders), Listing(orders, new("Shop.exe", 200, Thursday)), []);
        var record = PublishHistoryRecord.Create("key", Folder, DateTimeOffset.Now, output.Written);
        var project = Path.Combine(Path.GetTempPath(), "wpfstudio-ownership", "Shop");

        var plan = PublishFolderSafety.Plan(Folder, project, [], Listing(orders, new("Shop.exe", 200, Thursday)), PublishHistoryRecord.WrittenTo([record], Folder));

        Assert.True(plan.IsRefused);
        Assert.Contains("orders.db", plan.Refusal);
    }

    [Fact]
    public void TheFolderListingReadsEachFilesLastWriteTime()
    {
        var root = Directory.CreateTempSubdirectory("wpfstudio-ownership-").FullName;
        try
        {
            var path = Path.Combine(root, "orders.db");
            File.WriteAllText(path, "data");
            File.SetLastWriteTimeUtc(path, Monday);
            Assert.Equal(Monday, Assert.Single(PublishFolderListing.Read(root).Files).LastWriteUtc);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
