using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Packages;

namespace WpfStudio.Extensions.Tests.Host;

public sealed class StartRecordTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfstudio-starts-");

    private string Starting => Path.Combine(_folder.FullName, "Starting");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void OpenFindsWhoWasStartingWhenTheProgramEnded()
    {
        // What a process leaves that ended without closing its file.
        Directory.CreateDirectory(Starting);
        File.WriteAllText(Path.Combine(Starting, "gone.txt"), "First\nSecond");
        using var record = NewRecord();

        record.Open();

        Assert.Equal(["First", "Second"], record.Crashed);
        Assert.Empty(Directory.GetFiles(Starting));
    }

    [Fact]
    public void OpenLeavesAnotherWindowThatIsStillStartingAlone()
    {
        using var first = NewRecord();
        using var second = NewRecord();
        first.Begin("Slow");

        second.Open();

        Assert.Empty(second.Crashed);
        Assert.Equal("Slow", ReadStarting());
    }

    [Fact]
    public void EndTakesOnlyTheOneOffThatRuns()
    {
        using var record = NewRecord();
        record.Begin("First");
        record.Begin("Second");

        record.End("First");

        Assert.Equal("Second", ReadStarting());
    }

    [Fact]
    public void CloseBlamesNobodyForAnEndTheUserWanted()
    {
        using var record = NewRecord();
        record.Begin("Slow");

        record.Close();

        Assert.Empty(Directory.GetFiles(Starting));
    }

    private StartRecord NewRecord() => new(Options.Create(new ExtensionHostOptions { Data = _folder.FullName }));

    private string ReadStarting()
    {
        using var file = new FileStream(Assert.Single(Directory.GetFiles(Starting)), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);

        return reader.ReadToEnd();
    }
}
