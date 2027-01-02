using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Tests.Loading;

/// <summary>
/// Libraries that an extension keeps in folders of its own.
/// </summary>
public sealed class NestedLibrariesTests
{
    [Fact]
    public void FindLooksInEveryFolder()
    {
        using var folder = new LibraryFolder();
        var file = folder.Add("server/net8.0/Words.dll", "1.0.0.0");

        Assert.Equal(file, Find(folder, "Words", "1.0.0.0"), ignoreCase: true);
    }

    [Theory]
    [InlineData("1.0.0.0", "a")]
    [InlineData("1.5.0.0", "b")]
    [InlineData("3.0.0.0", "c")]
    [InlineData(null, "a")]
    public void FindTakesTheClosestThatIsNewEnough(string? version, string expected)
    {
        using var folder = new LibraryFolder();
        folder.Add("c/Words.dll", "3.0.0.0");
        folder.Add("a/Words.dll", "1.0.0.0");
        folder.Add("b/Words.dll", "2.0.0.0");

        Assert.Equal(Path.Combine(folder.Path, expected, "Words.dll"), Find(folder, "Words", version));
    }

    [Theory]
    [InlineData("Words", "2.0.0.0")]
    [InlineData("Letters", "1.0.0.0")]
    [InlineData("Broken", "1.0.0.0")]
    public void FindHasNothingForWhatIsTooOldOrMissingOrNoLibrary(string name, string version)
    {
        using var folder = new LibraryFolder();
        folder.Add("a/Words.dll", "1.0.0.0");
        folder.AddOther("a/Broken.dll");

        Assert.Null(Find(folder, name, version));
    }

    [Fact]
    public void FindLeavesOutTranslations()
    {
        using var folder = new LibraryFolder();
        folder.Add("de/Words.resources.dll", "1.0.0.0");
        var wanted = LibraryFolder.Wanted("Words.resources", "1.0.0.0");
        wanted.CultureName = "de";

        Assert.Null(new NestedLibraries(folder.Path).Find(wanted));
    }

    private static string? Find(LibraryFolder folder, string name, string? version) => new NestedLibraries(folder.Path).Find(LibraryFolder.Wanted(name, version));
}
