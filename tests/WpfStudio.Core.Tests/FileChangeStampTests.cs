using WpfStudio.Core.IO;

namespace WpfStudio.Core.Tests;

public sealed class FileChangeStampTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-stamp-").FullName;

    [Fact]
    public async Task AWriteThatPutsTheWriteTimeBackStillGivesAnotherStamp()
    {
        var path = Path.Combine(_folder, "A.cs");
        await File.WriteAllTextAsync(path, "class A{}");
        var before = FileChangeStamp.Of(path);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(before);
            return;
        }
        Assert.NotNull(before);
        Assert.Equal(before, FileChangeStamp.Of(path));

        var written = File.GetLastWriteTimeUtc(path);
        await Task.Delay(50);
        await File.WriteAllTextAsync(path, "class B{}");
        File.SetLastWriteTimeUtc(path, written);
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.NotEqual(before, FileChangeStamp.Of(path));
    }

    [Fact]
    public void AMissingFileHasNoStamp() => Assert.Null(FileChangeStamp.Of(Path.Combine(_folder, "Missing.cs")));

    [Fact]
    public void AStampCountsOnceTheChangeIsAFewSecondsOld()
    {
        var changed = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var stamp = new FileChangeStamp(changed.ToFileTimeUtc(), changed.ToFileTimeUtc());
        Assert.False(stamp.IsSettled(changed));
        Assert.False(stamp.IsSettled(changed.AddSeconds(3)));
        Assert.True(stamp.IsSettled(changed.AddSeconds(4)));
        // A clock that was set back proves nothing.
        Assert.False(stamp.IsSettled(changed.AddMinutes(-5)));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
