using System.Text;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Tests;

public sealed class AtomicFileTests
{
    private static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacesTheFileAndCreatesItsFolderLeavingNoTemporaryFile(bool writeThrough)
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "nested", "state.json");
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("first"), writeThrough: writeThrough);
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("second"), writeThrough: writeThrough);
        Assert.Equal("second", await File.ReadAllTextAsync(path));
        Assert.Equal(["state.json"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ACancelledWriteKeepsTheOldContentAndLeavesNoTemporaryFile()
    {
        var path = Path.Combine(NewDirectory(), "state.json");
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("kept"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("lost"), cancellation.Token));
        Assert.Equal("kept", await File.ReadAllTextAsync(path));
        Assert.Equal(["state.json"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    // Windows refuses to replace a file that is open without sharing its deletion. Other systems replace it regardless, so
    // there these two only show that a reader does no harm.
    [Fact]
    public async Task AWriteOutlastsAProgramThatHoldsTheFileForAMoment()
    {
        var path = Path.Combine(NewDirectory(), "state.json");
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("first"));
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var released = Task.Run(async () =>
        {
            await Task.Delay(150);
            reader.Dispose();
        });
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("second"));
        await released;
        Assert.Equal("second", await File.ReadAllTextAsync(path));
        Assert.Equal(["state.json"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AFileThatStaysHeldIsReportedAndKeepsItsContent()
    {
        var path = Path.Combine(NewDirectory(), "state.json");
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("kept"));
        Exception? failure;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            failure = await Record.ExceptionAsync(() => AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("refused")));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(failure is not null && AtomicFile.IsHeldByAnotherProgram(failure), failure?.ToString());
            Assert.Equal("kept", await File.ReadAllTextAsync(path));
        }
        else Assert.Null(failure);
        Assert.Equal(["state.json"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public void OnlyAFileHeldElsewhereIsWorthAnotherAttempt()
    {
        Assert.True(AtomicFile.IsHeldByAnotherProgram(new UnauthorizedAccessException()));
        Assert.True(AtomicFile.IsHeldByAnotherProgram(new IOException("sharing", unchecked((int)0x80070020))));
        Assert.True(AtomicFile.IsHeldByAnotherProgram(new IOException("lock", unchecked((int)0x80070021))));
        Assert.False(AtomicFile.IsHeldByAnotherProgram(new IOException("disk full", unchecked((int)0x80070070))));
        Assert.False(AtomicFile.IsHeldByAnotherProgram(new DirectoryNotFoundException()));
        Assert.False(AtomicFile.IsHeldByAnotherProgram(new FileNotFoundException()));
        Assert.False(AtomicFile.IsHeldByAnotherProgram(new InvalidOperationException()));
    }
}
