using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Tests.Packages;

namespace WpfStudio.Extensions.Tests.Installed;

public sealed class ExtensionStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfstudio-extensions-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task InstallAsyncUnpacksAndRemembersIt()
    {
        var store = await OpenAsync();
        var result = await store.InstallAsync(NewPackage(), new InstallOptions { Gallery = "Here" });
        var again = await OpenAsync();
        var extension = Assert.Single(again.Extensions);

        Assert.Equal("", result.Problem);
        Assert.False(result.IsRestartNeeded);
        Assert.Equal(("Sample.1234", "1.2.3", "Here"), (extension.Id, extension.Version, extension.Gallery));
        Assert.True(File.Exists(Path.Combine(again.FolderOf(extension), "data.txt")));
    }

    [Fact]
    public async Task ReadIndexAsyncHasWhatItContributes()
    {
        var store = await OpenAsync();
        var extension = (await store.InstallAsync(NewPackage())).Extension ?? throw new InvalidOperationException();
        var index = await store.ReadIndexAsync(extension);

        Assert.Equal("Sample.Package", Assert.Single(index?.Registration.Packages ?? []).ClassName);
    }

    [Fact]
    public async Task ReadIndexAsyncOfAnotherFormIsMadeAgain()
    {
        var store = await OpenAsync();
        var extension = (await store.InstallAsync(NewPackage())).Extension ?? throw new InvalidOperationException();
        await File.WriteAllTextAsync(Path.Combine(store.FolderOf(extension), ".wpfstudio-index.json"), "{}");
        var index = await store.ReadIndexAsync(extension);

        Assert.Single(index?.Registration.Packages ?? []);
    }

    [Fact]
    public async Task InstallAsyncNewVersionReplacesTheOldOneAtTheNextStart()
    {
        var store = await OpenAsync();
        await store.InstallAsync(NewPackage("1.0"));
        var result = await store.InstallAsync(NewPackage("2.0"));
        var foldersBefore = Directory.GetDirectories(store.Root).Length;
        var again = await OpenAsync();

        Assert.True(result.IsRestartNeeded);
        Assert.Equal(2, foldersBefore);
        Assert.Equal("2.0", Assert.Single(again.Extensions).Version);
        Assert.Single(Directory.GetDirectories(store.Root));
    }

    [Fact]
    public async Task UpdateAsyncLeavingExtensionIsGoneAtTheNextStart()
    {
        var store = await OpenAsync();
        var extension = (await store.InstallAsync(NewPackage())).Extension ?? throw new InvalidOperationException();
        await store.UpdateAsync(extension with { IsLeaving = true });
        var again = await OpenAsync();

        Assert.Empty(again.Extensions);
        Assert.Empty(Directory.GetDirectories(store.Root));
        Assert.Empty(Directory.GetFiles(store.Root, "*.vsix"));
    }

    [Fact]
    public async Task InstallAsyncOtherFileSaysWhy()
    {
        var file = Path.Combine(_folder.FullName, "other.vsix");
        await File.WriteAllTextAsync(file, "nothing");
        var result = await (await OpenAsync()).InstallAsync(file);

        Assert.Null(result.Extension);
        Assert.Contains("isn't a readable ZIP file", result.Problem);
    }

    [Fact]
    public async Task UpdateAsyncKeepsWhatAnotherWindowInstalled()
    {
        var first = await OpenAsync();
        var extension = (await first.InstallAsync(NewPackage())).Extension ?? throw new InvalidOperationException();
        var second = await OpenAsync();
        await second.InstallAsync(NewPackage(id: "Other.5678"));

        await first.UpdateAsync(extension with { IsEnabled = false });
        var again = await OpenAsync();

        Assert.Equal([("Other.5678", true), ("Sample.1234", false)], again.Extensions.Select(one => (one.Id, one.IsEnabled)).Order());
        Assert.All(again.Extensions, one => Assert.True(Directory.Exists(again.FolderOf(one))));
    }

    [Fact]
    public async Task OpenAsyncLeavesAFolderWholeThatAnotherWindowUses()
    {
        var store = await OpenAsync();
        var old = (await store.InstallAsync(NewPackage("1.0"))).Extension ?? throw new InvalidOperationException();
        var files = Directory.GetFiles(store.FolderOf(old), "*", SearchOption.AllDirectories);
        await store.InstallAsync(NewPackage("2.0"));

        await using (File.OpenRead(files.Last()))
        {
            await OpenAsync();

            Assert.Equal(files, Directory.GetFiles(store.FolderOf(old), "*", SearchOption.AllDirectories));
        }

        await OpenAsync();

        Assert.False(Directory.Exists(store.FolderOf(old)));
    }

    [Fact]
    public async Task OpenAsyncCleansNothingUpWhileAnotherWindowInstalls()
    {
        var store = await OpenAsync();
        await store.InstallAsync(NewPackage());
        var partial = Directory.CreateDirectory(Path.Combine(store.Root, "Other.partial"));
        await using (new FileStream(Path.Combine(store.Root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var again = await OpenAsync();

            Assert.Single(again.Extensions);
            Assert.True(Directory.Exists(partial.FullName));
        }
    }

    [Fact]
    public async Task OpenAsyncDamagedListStartsEmpty()
    {
        var store = await OpenAsync();
        await store.InstallAsync(NewPackage());
        await File.WriteAllTextAsync(Path.Combine(store.Root, "extensions.json"), "{ damaged");

        Assert.Empty((await OpenAsync()).Extensions);
    }

    private async Task<ExtensionStore> OpenAsync()
    {
        var store = new ExtensionStore(Options.Create(new ExtensionPaths { Installed = Path.Combine(_folder.FullName, "extensions") }));
        await store.OpenAsync();

        return store;
    }

    private string NewPackage(string version = "1.2.3", string id = "Sample.1234")
    {
        var file = Path.Combine(_folder.FullName, $"{Guid.NewGuid():N}.vsix");
        using var package = TestPackage.Zip(
            ("extension.vsixmanifest", TestPackage.Manifest.Replace("1.2.3", version).Replace("Sample.1234", id)),
            ("data.txt", "data"),
            ("Sample.pkgdef", "[$RootKey$\\Packages\\{11111111-2222-3333-4444-555555555555}]\n\"Class\"=\"Sample.Package\"\n"));
        File.WriteAllBytes(file, package.ToArray());

        return file;
    }
}
