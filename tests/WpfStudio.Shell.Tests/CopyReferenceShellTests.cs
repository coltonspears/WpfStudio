using System.Diagnostics;
using WpfStudio.App.Features.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>Where the selected lines are, as a web page of the repository and as a path.</summary>
public sealed class CopyReferenceShellTests
{
    [Fact]
    public async Task TheSelectedLinesAreLinkedAsTheyWereCommitted()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("src/Order.cs", "class Order\n{\n    int total;\n    int count;\n}\n");
        Git(test.Root, "init", "-q", "--initial-branch=main");
        Git(test.Root, "remote", "add", "origin", "git@github.com:contoso/shop.git");
        Git(test.Root, "add", "--", "src/Order.cs");
        Git(test.Root, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "Add orders");
        var commit = Git(test.Root, "rev-parse", "HEAD");
        await test.Shell.OpenDocumentAsync(path);
        var document = test.Shell.ActiveDocument!;
        await document.RefreshGitAsync(new GitService());

        // Two lines came in above since the commit.
        document.State.Content = "using System;\n\n" + document.State.Content;
        int start = document.State.Content.IndexOf("    int total", StringComparison.Ordinal);
        document.UpdateSelection(start, document.State.Content.IndexOf('}') - start);
        await test.Shell.CopyWebLinkCommand.ExecuteAsync(null);

        var link = $"https://github.com/contoso/shop/blob/{commit}/src/Order.cs#L3-L4";
        Assert.Equal(link, test.Desktop.Copied[^1]);
        Assert.Equal("Copied the link to lines 3 to 4 on GitHub. It opens once your last commit is pushed", test.Shell.Status);

        await test.Shell.OpenWebLinkCommand.ExecuteAsync(null);
        Assert.Equal(link, test.Desktop.Opened[^1]);

        test.Shell.CopyPathWithLineCommand.Execute(null);
        Assert.EndsWith("Order.cs:5-6", test.Desktop.Copied[^1], StringComparison.Ordinal);

        // The same lines' own commits, and none that changed only other lines of the file. What is only in the editor is not saved.
        await File.WriteAllTextAsync(path, "class Order\n{\n    int total;\n    int count;\n}\n// End\n");
        Git(test.Root, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-a", "-m", "Mark the end");
        test.Shell.Workspace = new(Path.Combine(test.Root, "Shop.sln"), "Test", [], []);
        await test.Shell.ShowLineHistoryCommand.ExecuteAsync(null);
        var git = test.Shell.Features.Git;
        await git.WhenLoadedAsync();
        Assert.Equal("src/Order.cs:3-4", git.CommitHistory.HistoryFilter);
        Assert.Equal(["Add orders"], git.CommitHistory.VisibleHistory.Select(entry => entry.Subject));
    }

    [Fact]
    public async Task AFileInNoRepositorySaysSo()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("notes.txt", "first\n"));

        await test.Shell.CopyWebLinkCommand.ExecuteAsync(null);

        Assert.Empty(test.Desktop.Copied);
        Assert.Equal("This file is in no Git repository, so it has no web page", test.Shell.Status);
    }

    private static string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output.Trim();
    }
}
