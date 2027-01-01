using System.Collections.Concurrent;
using WpfStudio.App.Services;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// A rename that arrives as two events, one with the old name and one with the new, as happens while several threads write below the
/// watched folder.
/// </summary>
public sealed class SplitRenameTests : IDisposable
{
    private const string ProjectName = "App.csproj";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-SplitRename-" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentQueue<KnownSourceChange> _changes = new();

    public SplitRenameTests() => Directory.CreateDirectory(_root);

    [Theory]
    [InlineData(@"state\layout.json.tmp", @"state\layout.json")]
    [InlineData(@"obj\Debug\View.g.cs.tmp", @"obj\Debug\View.g.cs")]
    [InlineData(@".git\index.lock", @".git\index")]
    [InlineData(@"obj\restore.tmp", @"obj\project.nuget.g.props")]
    public void AFileThatIsNoSourceReportsNothing(string oldName, string newName)
    {
        using var watcher = Watch("View.xaml");

        watcher.OnRenamed(OldHalf(oldName));
        watcher.OnRenamed(NewHalf(newName));

        Assert.Empty(_changes);
    }

    [Fact]
    public void AFolderBelowObjReportsNothing()
    {
        using var watcher = Watch("View.xaml");
        Directory.CreateDirectory(Path.Combine(_root, "obj", "Release"));

        watcher.OnRenamed(NewHalf(@"obj\Release"));

        Assert.Empty(_changes);
    }

    [Fact]
    public void ASaveOverAKnownFileReportsItsTextOnly()
    {
        using var watcher = Watch("View.xaml");

        watcher.OnRenamed(OldHalf("View.xaml.tmp"));
        watcher.OnRenamed(NewHalf("View.xaml"));

        Assert.Equal([new(Path.Combine(_root, "View.xaml"))], _changes);
    }

    [Theory]
    [InlineData("Added.cs")]
    [InlineData("Added.xaml")]
    [InlineData("Directory.Build.props")]
    public void ANewProjectInputAsksForAReload(string newName)
    {
        using var watcher = Watch("View.xaml");

        watcher.OnRenamed(NewHalf(newName));

        Assert.Equal([new(Path.Combine(_root, newName), RequiresReload: true)], _changes);
    }

    [Fact]
    public async Task AKnownFileThatIsGoneAsksForAReload()
    {
        using var watcher = Watch("View.xaml");

        watcher.OnRenamed(OldHalf("View.xaml"));

        await UntilAsync(() => !_changes.IsEmpty);
        Assert.Equal([new(Path.Combine(_root, "View.xaml"), RequiresReload: true)], _changes);
    }

    [Fact]
    public void AFolderOfSourcesAsksForAReloadUnderEitherName()
    {
        using var watcher = Watch(@"Views\View.xaml");
        Directory.CreateDirectory(Path.Combine(_root, "Pages"));

        watcher.OnRenamed(OldHalf("Views"));
        watcher.OnRenamed(NewHalf("Pages"));

        Assert.Equal(
            [
                new(Path.Combine(_root, "Views"), RequiresReload: true),
                new(Path.Combine(_root, "Pages"), RequiresReload: true)
            ],
            _changes);
    }

    // Two writers never got a rename apart. With these, about one in twenty arrives as two events.
    [Fact]
    public async Task ManyWritersSavingFilesThatAreNoSourcesReportNothing()
    {
        const int Writers = 8;
        const int SavesPerWriter = 100;
        var source = Path.Combine(_root, "View.xaml");
        await File.WriteAllTextAsync(source, "<Grid />");
        await File.WriteAllTextAsync(Path.Combine(_root, ProjectName), "<Project />");
        using var watcher = Watch("View.xaml");

        await Parallel.ForAsync(0, Writers, new ParallelOptions { MaxDegreeOfParallelism = Writers }, async (writer, token) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(_root, "state", $"{writer}")).FullName;

            for (int save = 0; save < SavesPerWriter; save++)
            {
                var temporary = Path.Combine(folder, $"{save}.tmp");
                await File.WriteAllTextAsync(temporary, "{}", token);
                File.Move(temporary, Path.Combine(folder, $"{save}.json"));
            }
        });

        // Events arrive in order, so once this one is here the others have been. It is written again in case it is lost in a full buffer.
        await UntilAsync(async () =>
        {
            await File.WriteAllTextAsync(source, "<Grid />");
            return _changes.Contains(new(source));
        });
        Assert.DoesNotContain(_changes, change => change.RequiresReload);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private KnownSourceFileWatcher Watch(string source) =>
        new([Path.Combine(_root, source), Path.Combine(_root, ProjectName)], _changes.Enqueue, TimeSpan.Zero);

    private RenamedEventArgs OldHalf(string oldName) => new(WatcherChangeTypes.Renamed, _root, name: null, oldName);

    private RenamedEventArgs NewHalf(string newName) => new(WatcherChangeTypes.Renamed, _root, newName, oldName: null);
}
