using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Shell.Tests;

/// <summary>A reviewed project file change that cannot be saved leaves no buffer holding it, so the next command can read the project file again.</summary>
public sealed class ExplorerProjectFileSaveTests
{
    [Fact]
    public async Task AProjectFileThatCannotBeSavedIsPutBackAsItWas()
    {
        await using var context = new ShellTestContext();
        const string before = "<Project>\n</Project>\n";
        var project = Path.GetFullPath(await context.CreateFileAsync("Shop/Shop.csproj", before));
        var host = (ISolutionExplorerFileHost)context.Shell;
        var change = new FileChange(project, before, "<Project>\n  <ItemGroup />\n</Project>\n", "List a file");

        // A build that reads the file holds it, so saving it fails.
        using (await XamlBuildSourceLease.AcquireAsync([project]))
        {
            var pending = host.ReviewAndApplyAsync("Update Shop.csproj", [change], "", save: true);
            Assert.True(context.Shell.ChangeReview.IsOpen);
            context.Shell.ChangeReview.AcceptCommand.Execute(null);
            var failure = await Assert.ThrowsAsync<IOException>(() => pending);
            Assert.Contains("The change to Shop.csproj was undone.", failure.Message);
        }

        Assert.Equal(before, await File.ReadAllTextAsync(project));
        Assert.True(context.Store.Find(project) is null or { IsDirty: false });
        Assert.Equal(before, await host.ReadProjectFileAsync(project));
    }
}
