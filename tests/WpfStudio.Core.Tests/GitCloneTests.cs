using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

public sealed class GitCloneTests
{
    [Theory]
    [InlineData("https://github.com/dotnet/wpf.git", "wpf")]
    [InlineData(" https://github.com/dotnet/wpf/ ", "wpf")]
    [InlineData("git clone https://github.com/dotnet/wpf.git", "wpf")]
    [InlineData("https://github.com/dotnet/wpf/tree/main/src", "wpf")]
    [InlineData("https://github.com/dotnet/wpf?tab=readme-ov-file", "wpf")]
    [InlineData("git@github.com:dotnet/wpf.git", "wpf")]
    [InlineData("ssh://git@host:2222/team/My.App.git", "My.App")]
    [InlineData("https://dev.azure.com/org/My%20Project/_git/My%20App", "My App")]
    [InlineData(@"C:\Repositories\Shared.git", "Shared")]
    public void NamesTheFolderAsGitDoes(string address, string folder)
    {
        Assert.Null(GitCloneAddress.Problem(address));
        Assert.Equal(folder, GitCloneAddress.FolderName(address));
    }

    [Theory]
    [InlineData("")]
    [InlineData("wpf")]
    [InlineData("--upload-pack=calc.exe")]
    [InlineData("ext::sh -c calc")]
    [InlineData("https://github.com/")]
    [InlineData("javascript:alert(1)")]
    public void RefusesWhatIsNoRepository(string address) => Assert.NotNull(GitCloneAddress.Problem(address));

    [Theory]
    [InlineData("https://github.com/dotnet/wpf", true)]
    [InlineData("https://example.com/team/app.git", true)]
    [InlineData("git@github.com:dotnet/wpf.git", true)]
    [InlineData("https://example.com/some/page", false)]
    [InlineData("var x = 1;", false)]
    [InlineData(@"C:\Repositories\Shared.git", false)]
    [InlineData(null, false)]
    public void TakesOnlyRepositoriesFromTheClipboard(string? text, bool likely) => Assert.Equal(likely, GitCloneAddress.IsLikely(text));

    [Theory]
    [InlineData("remote: Counting objects:  50% (5/10)", "Counting objects", 1)]
    [InlineData("Receiving objects:   0% (1/1000)", "Receiving objects", 5)]
    [InlineData("Receiving objects: 100% (1000/1000), 12.40 MiB | 6.10 MiB/s, done.", "Receiving objects, 12.40 MiB | 6.10 MiB/s", 75)]
    [InlineData("Updating files: 100% (52/52), done.", "Updating files", 100)]
    public void ReadsProgress(string line, string text, double percent) => Assert.Equal(new GitCloneProgress(text, percent), GitCloneProgress.Parse(line));

    [Theory]
    [InlineData("Cloning into 'wpf'...")]
    [InlineData("fatal: repository 'https://github.com/a/b/' not found")]
    public void LeavesOtherLines(string line) => Assert.Null(GitCloneProgress.Parse(line));
}
