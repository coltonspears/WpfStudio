using System.Text;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Tests;

public sealed class SharedFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-shared-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_folder, "file.txt");
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    /// <summary>A save moves a new file over the old one, which holds the old one open with delete access for an instant.</summary>
    [Fact]
    public async Task AFileThatIsBeingReplacedCanBeRead()
    {
        var path = Write("kept");
        await using var replacing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose);

        if (OperatingSystem.IsWindows()) Assert.ThrowsAny<IOException>(() => File.ReadAllText(path));
        Assert.Equal("kept", SharedFile.ReadAllText(path));
        Assert.Equal("kept", await SharedFile.ReadAllTextAsync(path));
        Assert.Equal("kept"u8.ToArray(), SharedFile.ReadAllBytes(path));
        Assert.Equal("kept"u8.ToArray(), await SharedFile.ReadAllBytesAsync(path));
    }

    [Fact]
    public void AnotherProgramCanWriteTheFileWhileItIsRead()
    {
        var path = Write("before");
        using (SharedFile.OpenRead(path)) File.WriteAllText(path, "after");
        Assert.Equal("after", SharedFile.ReadAllText(path));
    }

    [Theory]
    [InlineData("utf-8", false)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", true)]
    [InlineData("utf-16BE", true)]
    [InlineData("utf-32", true)]
    public async Task TextIsDecodedAsFileDoes(string name, bool mark)
    {
        Encoding encoding = name == "utf-8" ? new UTF8Encoding(mark) : Encoding.GetEncoding(name);
        var path = Write("Café, 你好\r\n", encoding);

        Assert.Equal(File.ReadAllText(path), SharedFile.ReadAllText(path));
        Assert.Equal(File.ReadAllText(path), await SharedFile.ReadAllTextAsync(path));
        Assert.Equal(File.ReadAllBytes(path), SharedFile.ReadAllBytes(path));
        Assert.Equal(File.ReadAllBytes(path), await SharedFile.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task AMissingFileAndACancelledReadFailAsFileDoes()
    {
        var missing = Path.Combine(_folder, "missing.txt");
        Assert.Throws<FileNotFoundException>(() => SharedFile.ReadAllText(missing));
        await Assert.ThrowsAsync<FileNotFoundException>(() => SharedFile.ReadAllBytesAsync(missing));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SharedFile.ReadAllTextAsync(Write("text"), new CancellationToken(canceled: true)));
    }
}
