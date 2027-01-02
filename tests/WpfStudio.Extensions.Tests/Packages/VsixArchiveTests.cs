using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Tests.Packages;

public sealed class VsixArchiveTests
{
    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("C:/outside.txt")]
    [InlineData("a/b.txt:stream")]
    [InlineData("a/..%2F..%2Foutside.txt")]
    [InlineData("a/.. /b.txt")]
    public void OpenPathOutsideThePackageIsRefused(string path)
    {
        Assert.Throws<InvalidVsixException>(() => VsixArchive.Open(TestPackage.Zip((path, "x"))));
    }

    [Fact]
    public void OpenEscapedNamesAreReadAsWritten()
    {
        using var archive = VsixArchive.Open(TestPackage.Zip(("My%20Folder/a%23b.txt", "text")));

        Assert.Equal("My Folder/a#b.txt", Assert.Single(archive.Files).Path);
        Assert.Equal("text"u8, archive.Read("my folder\\A#B.txt"));
    }

    [Fact]
    public void OpenPackagingPartsAreLeftOut()
    {
        using var archive = VsixArchive.Open(TestPackage.Zip(("[Content_Types].xml", "x"), ("_rels/.rels", "x"), ("package/services/digital-signature/origin.psdor", "x"), ("a.txt", "x")));

        Assert.Equal("a.txt", Assert.Single(archive.Files).Path);
        Assert.True(archive.IsSigned);
    }

    [Fact]
    public void OpenMoreThanTheLimitIsRefused()
    {
        var limits = new VsixLimits { MaxTotalBytes = 5 };

        Assert.Throws<InvalidVsixException>(() => VsixArchive.Open(TestPackage.Zip(("a.txt", "123"), ("b.txt", "456")), limits));
    }

    [Fact]
    public void OpenOtherFileSaysItIsNoPackage()
    {
        var error = Assert.Throws<InvalidVsixException>(() => VsixArchive.Open(new MemoryStream([1, 2, 3])));

        Assert.Contains("isn't a readable ZIP file", error.Message);
    }

    [Fact]
    public void ExtractToWritesEveryFile()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-vsix-");
        try
        {
            using var archive = VsixArchive.Open(TestPackage.Zip(("a.txt", "one"), ("sub/b.txt", "two")));
            archive.ExtractTo(folder.FullName);

            Assert.Equal("one", File.ReadAllText(Path.Combine(folder.FullName, "a.txt")));
            Assert.Equal("two", File.ReadAllText(Path.Combine(folder.FullName, "sub", "b.txt")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
