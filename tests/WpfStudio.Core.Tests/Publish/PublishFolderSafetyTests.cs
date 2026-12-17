using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>"Delete existing files first" deletes an earlier publish's output and nothing else; every refusal is tested.</summary>
public sealed class PublishFolderSafetyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-publish-safety-").FullName;
    private string Project => Path.Combine(_root, "Shop App");
    private string Output => Path.Combine(Project, "bin", "publish");
    private string Profile => Path.Combine(_root, "profile");

    public void Dispose() => Directory.Delete(_root, true);

    private static PublishFolderListing Listing(string folder, params string[] files) =>
        new(PublishPaths.Trim(folder), true, [.. files.Select(file => new PublishFileInfo(file, 10))], [], false, false, false);

    private PublishCleanupPlan Plan(string folder, PublishFolderListing? listing = null, params string[] written) =>
        PublishFolderSafety.Plan(folder, Project, [Profile], listing ?? Listing(folder), written);

    [Fact]
    public void TheProjectFolderIsRefused() => Assert.Contains("project folder", Plan(Project).Refusal);

    [Fact]
    public void AFolderHoldingTheProjectIsRefused()
    {
        Assert.Contains("holds the project folder", Plan(_root).Refusal);
        Assert.True(Plan(Path.GetDirectoryName(_root)!).IsRefused);
    }

    [Fact]
    public void ADriveRootIsRefused()
    {
        var root = Path.GetPathRoot(_root)!;
        Assert.Contains("drive root", PublishFolderSafety.Plan(root, Project, [], Listing(root), []).Refusal);
    }

    [Fact]
    public void TheUsersProfileAndAFolderHoldingItAreRefused()
    {
        Assert.Contains("never deletes from", Plan(Profile).Refusal);
        var inside = Path.Combine(Profile, "Desktop", "publish");
        Assert.False(PublishFolderSafety.Plan(inside, Project, [Profile], Listing(inside, "Shop.exe"), ["Shop.exe"]).IsRefused);
        Assert.Contains(PublishFolderSafety.SystemFolders(), folder => PublishPaths.Same(folder, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
    }

    [Fact]
    public void AFolderWithGitOrALinkIsRefused()
    {
        Assert.Contains(".git", Plan(Output, Listing(Output, "Shop.exe") with { HasGit = true }, "Shop.exe").Refusal);
        Assert.Contains("link", Plan(Output, Listing(Output, "Shop.exe") with { HasLinks = true }, "Shop.exe").Refusal);
        Assert.True(Plan(Output, Listing(Output, "Shop.exe") with { TooLarge = true }, "Shop.exe").IsRefused);
    }

    [Fact]
    public void AFolderWithFilesAPublishDidNotWriteIsRefusedAndNamesThem()
    {
        var plan = Plan(Output, Listing(Output, "Shop.exe", "notes.txt", Path.Combine("data", "orders.db")), "Shop.exe");
        Assert.True(plan.IsRefused);
        Assert.Contains("2 files", plan.Refusal);
        Assert.Contains("notes.txt", plan.Refusal);
        Assert.Empty(plan.Files);
        // Never published here: every file is unknown.
        Assert.True(Plan(Output, Listing(Output, "Shop.exe")).IsRefused);
    }

    [Fact]
    public void AnEarlierPublishsFilesAreListedForConfirmation()
    {
        var plan = Plan(Output, Listing(Output, "Shop.exe", Path.Combine("runtimes", "native.dll")), "Shop.exe", "runtimes\\native.dll");
        Assert.False(plan.IsRefused);
        Assert.Equal(2, plan.Files.Count);
        Assert.Equal(20, plan.Bytes);
        var missing = Path.Combine(Project, "bin", "new");
        Assert.Empty(PublishFolderSafety.Plan(missing, Project, [Profile], new(missing, false, [], [], false, false, false), []).Files);
    }

    [Fact]
    public void DeleteRemovesOnlyTheConfirmedFilesAndTheFoldersLeftEmpty()
    {
        Directory.CreateDirectory(Path.Combine(Output, "runtimes", "win-x64"));
        File.WriteAllText(Path.Combine(Output, "Shop.exe"), "exe");
        File.WriteAllText(Path.Combine(Output, "runtimes", "win-x64", "native.dll"), "dll");
        var listing = PublishFolderListing.Read(Output);
        var plan = PublishFolderSafety.Plan(Output, Project, [Profile], listing, ["Shop.exe", Path.Combine("runtimes", "win-x64", "native.dll")]);
        Assert.False(plan.IsRefused);

        Assert.Equal(2, PublishFolderSafety.Delete(plan, PublishFolderListing.Read(Output)));

        Assert.True(Directory.Exists(Output));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Output));
    }

    [Fact]
    public void DeleteDoesNothingWhenTheFolderChangedAfterItWasListed()
    {
        Directory.CreateDirectory(Output);
        File.WriteAllText(Path.Combine(Output, "Shop.exe"), "exe");
        var plan = PublishFolderSafety.Plan(Output, Project, [Profile], PublishFolderListing.Read(Output), ["Shop.exe"]);
        File.WriteAllText(Path.Combine(Output, "added later.txt"), "mine");

        Assert.Throws<InvalidOperationException>(() => PublishFolderSafety.Delete(plan, PublishFolderListing.Read(Output)));

        Assert.True(File.Exists(Path.Combine(Output, "Shop.exe")));
        Assert.True(File.Exists(Path.Combine(Output, "added later.txt")));
        Assert.Throws<InvalidOperationException>(() => PublishFolderSafety.Delete(Plan(Project), PublishFolderListing.Read(Output)));
    }

    [Fact]
    public void ReadingAFolderFindsGitWithoutEnteringIt()
    {
        Directory.CreateDirectory(Path.Combine(Output, ".git", "objects"));
        File.WriteAllText(Path.Combine(Output, ".git", "objects", "a"), "");
        File.WriteAllText(Path.Combine(Output, "Shop.exe"), "exe");
        var listing = PublishFolderListing.Read(Output);
        Assert.True(listing.HasGit);
        Assert.Equal(["Shop.exe"], listing.Files.Select(file => file.RelativePath));
        Assert.False(PublishFolderListing.Read(Path.Combine(_root, "none")).Exists);
    }

    [Fact]
    public void AnOutputFolderThatIsItselfALinkIsRefusedAndNothingBehindItIsDeleted()
    {
        // The real files live elsewhere; the output folder is a link to them, with matching history.
        var elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "Shop.exe"), "exe");
        Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
        Directory.CreateSymbolicLink(Output, elsewhere);

        var listing = PublishFolderListing.Read(Output);
        Assert.True(listing.IsLinked);
        Assert.False(listing.HasLinks);
        var plan = PublishFolderSafety.Plan(Output, Project, [Profile], listing, ["Shop.exe"]);
        Assert.Contains("link", plan.Refusal);

        // The check before deleting refuses it too, whatever plan it is given.
        var confirmed = new PublishCleanupPlan(PublishPaths.Trim(Output), null, [new("Shop.exe", 3)]);
        Assert.Throws<InvalidOperationException>(() => PublishFolderSafety.Delete(confirmed, PublishFolderListing.Read(Output)));
        Assert.True(File.Exists(Path.Combine(elsewhere, "Shop.exe")));
    }

    [Fact]
    public void AnOutputFolderInsideALinkToAGuardedFolderIsRefused()
    {
        // The typed path is not inside the guarded folder; the link above it leads there.
        var guarded = Path.Combine(_root, "Documents");
        Directory.CreateDirectory(Path.Combine(guarded, "publish"));
        File.WriteAllText(Path.Combine(guarded, "publish", "Shop.exe"), "exe");
        var link = Path.Combine(_root, "shortcut");
        Directory.CreateSymbolicLink(link, guarded);
        var output = Path.Combine(link, "publish");

        var listing = PublishFolderListing.Read(output);
        Assert.True(listing.IsLinked);
        Assert.Equal(["Shop.exe"], listing.Files.Select(file => file.RelativePath));
        var plan = PublishFolderSafety.Plan(output, Project, [guarded], listing, ["Shop.exe"]);
        Assert.Contains("link", plan.Refusal);

        var confirmed = new PublishCleanupPlan(PublishPaths.Trim(output), null, [new("Shop.exe", 3)]);
        Assert.Throws<InvalidOperationException>(() => PublishFolderSafety.Delete(confirmed, PublishFolderListing.Read(output)));
        Assert.True(File.Exists(Path.Combine(guarded, "publish", "Shop.exe")));
        Assert.False(PublishFolderListing.Read(guarded).IsLinked);
    }
}
