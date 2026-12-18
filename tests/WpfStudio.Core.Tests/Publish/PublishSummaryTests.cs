using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>What a publish left behind, and how it compares with the previous publish of the same profile.</summary>
public sealed class PublishSummaryTests
{
    private static readonly PublishFileInfo[] Files =
    [
        new("ShopApp.exe", 150_000), new("ShopApp.dll", 90_000), new("ShopApp.pdb", 40_000), new(Path.Combine("runtimes", "win-x64", "native", "e_sqlite3.dll"), 1_700_000),
        new("Newtonsoft.Json.dll", 700_000), new("ShopApp.runtimeconfig.json", 400), new("appsettings.json", 900),
    ];

    [Fact]
    public void TheSummaryCountsSizesAndFindsTheProgram()
    {
        var summary = PublishSummary.Of(Files, "ShopApp");
        Assert.Equal(7, summary.FileCount);
        Assert.Equal(2_681_300, summary.TotalBytes);
        Assert.Equal([Path.Combine("runtimes", "win-x64", "native", "e_sqlite3.dll"), "Newtonsoft.Json.dll", "ShopApp.exe", "ShopApp.dll", "ShopApp.pdb"], summary.Largest.Select(file => file.RelativePath));
        Assert.Equal("ShopApp.exe", summary.Executable);
        Assert.Equal("ShopApp.dll", PublishSummary.Of([.. Files.Where(file => file.RelativePath != "ShopApp.exe")], "ShopApp").Executable);
        Assert.Null(PublishSummary.Of([], "ShopApp").Executable);
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1,023 bytes")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(150 * 1024 * 1024, "150 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.0 GB")]
    public void SizesReadAsPeopleReadThem(long bytes, string text) => Assert.Equal(text, PublishSummary.FormatSize(bytes));

    [Fact]
    public void ThePreviousPublishOfTheSameProfileIsComparedAndReplaced()
    {
        var project = Path.Combine(PublishRulesTests.Root, "Shop", "Shop.csproj");
        var key = PublishHistoryRecord.KeyOf(project, "FolderProfile");
        Assert.Equal(key, PublishHistoryRecord.KeyOf(project.ToUpperInvariant(), "folderprofile"));
        Assert.NotEqual(key, PublishHistoryRecord.KeyOf(project, null));
        var folder = Path.Combine(PublishRulesTests.Root, "Shop", "bin", "publish");
        var before = PublishHistoryRecord.Create(key, folder, new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero), [new("ShopApp.exe", 3 * 1024 * 1024)]);
        var now = PublishSummary.Of([new("ShopApp.exe", 2 * 1024 * 1024)], "ShopApp");

        var text = PublishHistoryRecord.Compare(before, now);

        Assert.StartsWith("Last time 3.0 MB in 1 file (Dec 1", text);
        Assert.EndsWith("now 2.0 MB in 1 file: 1.0 MB smaller.", text);
        Assert.Null(PublishHistoryRecord.Compare(null, now));
        var other = PublishHistoryRecord.Create(PublishHistoryRecord.KeyOf(project, null), folder, DateTimeOffset.UnixEpoch, [new("Old.dll", 1)]);
        var replaced = PublishHistoryRecord.With([before, other], before with { TotalBytes = 1 });
        Assert.Equal([1, other.TotalBytes], replaced.Select(record => record.TotalBytes));
        Assert.Equal(["ShopApp.exe", "Old.dll"], PublishHistoryRecord.WrittenTo(replaced, folder + Path.DirectorySeparatorChar).Order(StringComparer.Ordinal).Reverse());
    }
}
