using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

public sealed class GitIgnoreRulesTests
{
    [Theory]
    [InlineData("src/App/secrets.json", GitIgnoreScope.File, "/src/App/secrets.json")]
    [InlineData("src/App/secrets.json", GitIgnoreScope.Folder, "/src/App/")]
    [InlineData("src/App/secrets.json", GitIgnoreScope.Extension, "*.json")]
    [InlineData("notes.txt", GitIgnoreScope.File, "/notes.txt")]
    [InlineData("notes.txt", GitIgnoreScope.Folder, null)]
    [InlineData("LICENSE", GitIgnoreScope.Extension, null)]
    [InlineData("logs/", GitIgnoreScope.File, "/logs/")]
    [InlineData("logs/", GitIgnoreScope.Folder, null)]
    [InlineData("a/b [1].log", GitIgnoreScope.File, "/a/b \\[1\\].log")]
    [InlineData("a/.env", GitIgnoreScope.Extension, "*.env")]
    public void ARuleCoversTheFileItsFolderOrItsType(string path, GitIgnoreScope scope, string? rule) => Assert.Equal(rule, GitIgnoreRules.RuleFor(path, scope));

    [Fact]
    public void ARuleGoesOnALineOfItsOwnOnce()
    {
        Assert.Equal("/a\n", GitIgnoreRules.Add("", "/a"));
        Assert.Equal("bin/\r\nobj/\r\n/a\r\n", GitIgnoreRules.Add("bin/\r\nobj/", "/a"));
        Assert.Equal("bin/\n/a\n", GitIgnoreRules.Add("bin/\n/a\n", "/a"));
    }

    [Theory]
    [InlineData("src/App.cs:12-20", "src/App.cs", 12, 20)]
    [InlineData(" src\\App.cs:7 ", "src/App.cs", 7, 7)]
    public void LinesStandBehindThePath(string text, string path, int first, int last) => Assert.Equal((path, first, last), GitWorkflow.HistoryLines(text));

    [Theory]
    [InlineData("src/App.cs")]
    [InlineData("src/App.cs:")]
    [InlineData("src/App.cs:20-12")]
    [InlineData("src/App.cs:0")]
    [InlineData(":4")]
    public void OtherTextNamesNoLines(string text) => Assert.Null(GitWorkflow.HistoryLines(text));
}
