using System.Diagnostics;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.GitClone;

namespace WpfStudio.Shell.Tests;

public sealed class GitCloneViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("GitClone").FullName;

    [Fact]
    public async Task FillsTheFormFromTheClipboardAndKeepsATypedName()
    {
        var host = new Host { ClipboardText = "https://github.com/dotnet/wpf.git" };
        var clone = new GitCloneViewModel(host, (_, _, _) => Task.CompletedTask) { ParentFolder = _root };
        await clone.OpenAsync();
        Assert.True(clone.IsOpen);
        Assert.Equal(("https://github.com/dotnet/wpf.git", "wpf"), (clone.Address, clone.FolderName));
        Assert.True(clone.CloneCommand.CanExecute(null));

        clone.Address = "https://github.com/dotnet/runtime";
        Assert.Equal("runtime", clone.FolderName);
        clone.FolderName = "mine";
        clone.Address = "https://github.com/dotnet/roslyn";
        Assert.Equal("mine", clone.FolderName);
        Assert.Equal(Path.Combine(_root, "mine"), clone.Target);

        clone.Address = "roslyn";
        Assert.NotEmpty(clone.Problem);
        Assert.False(clone.CloneCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpensTheOnlySolutionAndRemembersTheFolder()
    {
        var host = new Host();
        var clone = new GitCloneViewModel(host, (request, line, _) =>
        {
            line("Receiving objects: 100% (4/4), done.");
            Write(request.Target, "src/App/App.csproj", "App.slnx");
            return Task.CompletedTask;
        }) { ParentFolder = _root, Address = "https://github.com/a/App" };
        await clone.CloneCommand.ExecuteAsync(null);
        Assert.Equal([Path.Combine(_root, "App", "App.slnx")], host.Opened);
        Assert.True(host.Saved);
        Assert.False(clone.IsOpen);
        Assert.Equal(75, clone.Percent);
    }

    [Fact]
    public async Task OffersAChoiceNearestToTheRootFirst()
    {
        var host = new Host();
        var clone = new GitCloneViewModel(host, (request, _, _) =>
        {
            Write(request.Target, "samples/Demo/Demo.sln", "Tools.sln", "App.sln", "src/App/App.csproj");
            return Task.CompletedTask;
        }) { ParentFolder = _root, Address = "https://github.com/a/App" };
        await clone.CloneCommand.ExecuteAsync(null);
        Assert.Empty(host.Opened);
        Assert.True(clone.IsDone);
        Assert.Equal(["App.sln", "Tools.sln", "Demo.sln"], clone.Found!.Select(found => found.Name));
        await clone.OpenFoundCommand.ExecuteAsync(clone.Found![1]);
        Assert.Equal([Path.Combine(_root, "App", "Tools.sln")], host.Opened);
    }

    [Fact]
    public async Task StopsAndSaysWhatWentWrong()
    {
        var clone = new GitCloneViewModel(new Host(), (_, _, token) => Task.Delay(Timeout.Infinite, token)) { ParentFolder = _root, Address = "https://github.com/a/App" };
        var running = clone.CloneCommand.ExecuteAsync(null);
        Assert.True(clone.IsRunning);
        Assert.False(clone.CloseCommand.CanExecute(null));
        clone.StopCommand.Execute(null);
        await running;
        Assert.StartsWith("Cancelled", clone.Error, StringComparison.Ordinal);
        Assert.True(clone.IsFormShown);

        clone = new GitCloneViewModel(new Host(), (_, _, _) => throw new InvalidOperationException("repository not found")) { ParentFolder = _root, Address = "https://github.com/a/App" };
        await clone.CloneCommand.ExecuteAsync(null);
        Assert.Equal("repository not found", clone.Error);
    }

    [Fact]
    public void SuggestsTheFolderBesideTheLastRepository()
    {
        Write(_root, "One/.git/HEAD", "One/src/One.sln");
        Assert.Equal(_root, GitCloneViewModel.SuggestedParent(Path.Combine(_root, "One", "src", "One.sln")));
        Assert.EndsWith(Path.Combine("source", "repos"), GitCloneViewModel.SuggestedParent(null), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClonesARepositoryAndRemovesOneThatFails()
    {
        var service = new GitService();
        var origin = Path.Combine(_root, "Origin");
        Write(origin, "App.sln");
        await service.InitializeAsync(origin);
        Assert.Contains("[Oo]bj/", await File.ReadAllTextAsync(Path.Combine(origin, ".gitignore")), StringComparison.Ordinal);
        Git(origin, "add", "-A");
        Git(origin, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "commit", "-m", "First");

        var target = Path.Combine(_root, "new", "Copy");
        var lines = new List<string>();
        await service.CloneAsync(new(origin, target, null, LatestOnly: false, Submodules: true), line => { lock (lines) lines.Add(line); });
        Assert.True(File.Exists(Path.Combine(target, "App.sln")));
        Assert.Contains(lines, line => line.StartsWith("Cloning into", StringComparison.Ordinal));
        await Assert.ThrowsAsync<IOException>(() => service.CloneAsync(new(origin, target, null, false, false), _ => { }));

        var missing = Path.Combine(_root, "Missing");
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CloneAsync(new(origin, missing, "no-such-branch", false, false), _ => { }));
        Assert.Contains("no-such-branch", failure.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(missing));

        // One that was stopped half way, in a folder that was there before.
        File.SetAttributes(Path.Combine(target, "App.sln"), FileAttributes.ReadOnly);
        GitService.RemoveClone(target, keepFolder: true);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        GitService.RemoveClone(target, keepFolder: false);
        Assert.False(Directory.Exists(target));
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private static void Write(string root, params string[] files)
    {
        foreach (var file in files.Select(file => Path.Combine(root, file)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "");
        }
    }

    private static void Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git", arguments) { WorkingDirectory = directory, CreateNoWindow = true };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class Host : IGitCloneHost
    {
        public List<string> Opened { get; } = [];
        public bool Saved { get; private set; }
        public string? LastWorkspace => null;
        public string? ClipboardText { get; init; }
        public Task<string?> PickFolderAsync(string title, string? start) => Task.FromResult<string?>(null);
        public void ShowFolder(string path) { }
        public void SaveCloneFolder() => Saved = true;

        public Task OpenClonedAsync(string path)
        {
            Opened.Add(path);
            return Task.CompletedTask;
        }
    }
}
