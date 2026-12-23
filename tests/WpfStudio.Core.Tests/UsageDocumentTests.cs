using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.Core.Tests;

/// <summary>The files kept about the use of a control: the script, the captions and the page.</summary>
public sealed class UsageDocumentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-usage").FullName;
    private static readonly UsageScript Script = new("Order form", [
        new("Every order starts with a name.", PreviewDemoAction.Type, "CustomerBox", Value: "Ada"),
        new(Action: PreviewDemoAction.Click, Target: "Save"),
        new("Done.", Hold: 2)], "Views/OrderView.xaml", Summary: "Takes one order.", Properties: [new("Total", "The price | with tax.")]);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task AScriptIsReadBackAsItWasSaved()
    {
        var files = UsageFiles.For(_folder, "OrderView");
        Assert.Null(await UsageScript.LoadAsync(files.Script));
        await Script.SaveAsync(files.Script);
        string text = await File.ReadAllTextAsync(files.Script);
        // Written for people: names rather than numbers, and nothing that says no more than the default.
        Assert.Contains("\"action\": \"type\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("audioPath", text, StringComparison.Ordinal);
        Assert.DoesNotContain("null", text, StringComparison.Ordinal);
        var read = (await UsageScript.LoadAsync(files.Script))!;
        Assert.Equal(Script.Steps, read.Steps);
        Assert.Equal((Script.Title, Script.View, Script.Summary, true, false), (read.Title, read.View, read.Summary, read.Captions, read.Dark));
        Assert.Equal(Script.Properties, read.Properties);
    }

    [Fact]
    public async Task CaptionsTurnedOffStayOff()
    {
        string path = Path.Combine(_folder, "usage.json");
        await (Script with { Captions = false, Voice = "" }).SaveAsync(path);
        var read = (await UsageScript.LoadAsync(path))!;
        Assert.Equal((false, ""), (read.Captions, read.Voice));
    }

    [Theory]
    [InlineData("{", "is not a usage script")]
    [InlineData("{ \"title\": \"x\" }", "has no title or no steps")]
    [InlineData("{ \"title\": \"x\", \"steps\": [{ \"action\": \"juggle\" }] }", "is not a usage script")]
    [InlineData("{ \"title\": \"x\", \"steps\": [], \"version\": 2 }", "later version")]
    public async Task AFileThatIsNoScriptSaysSo(string text, string problem)
    {
        string path = Path.Combine(_folder, "usage.json");
        await File.WriteAllTextAsync(path, text);
        Assert.Contains(problem, (await Assert.ThrowsAsync<InvalidDataException>(() => UsageScript.LoadAsync(path))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OrderView", "OrderView")]
    [InlineData("Star rating <T>", "Star-rating--T")]
    [InlineData("..", "Control")]
    public void TheFolderIsNamedAfterTheControl(string name, string folder)
    {
        var files = UsageFiles.For(_folder, name);
        Assert.Equal(Path.Combine(_folder, "docs", "controls", folder), files.Directory);
        Assert.Equal(folder + ".mp4", Path.GetFileName(files.Video));
    }

    private Task<UsageFiles> FindAsync(string name, string view, string? control = null, string project = "Shop") =>
        UsageFiles.FindAsync(_folder, UsageOwner.Of(_folder, name, Path.Combine(_folder, view), control, Path.Combine(_folder, project)));

    private async Task WriteViewAsync(string view)
    {
        string path = Path.Combine(_folder, view);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "<Window />");
    }

    [Fact]
    public async Task TwoViewsOfOneNameHaveFoldersOfTheirOwn()
    {
        await WriteViewAsync("Shop/MainWindow.xaml");
        var first = await FindAsync("MainWindow", "Shop/MainWindow.xaml");
        Assert.Equal("MainWindow", first.Name);
        await (Script with { View = "Shop/MainWindow.xaml" }).SaveAsync(first.Script);
        Assert.Equal(first, await FindAsync("MainWindow", "Shop/MainWindow.xaml"));

        var second = await FindAsync("MainWindow", "Admin/MainWindow.xaml", project: "Admin");
        Assert.Equal("MainWindow-Admin", second.Name);
        await (Script with { View = "Admin/MainWindow.xaml" }).SaveAsync(second.Script);
        File.Delete(first.Script);
        Assert.Equal(second, await FindAsync("MainWindow", "Admin/MainWindow.xaml", project: "Admin"));
    }

    [Fact]
    public async Task AScriptStaysWithAViewThatWasMovedAndWithTheControlItDeclares()
    {
        await WriteViewAsync("Shop/Views/OrderView.xaml");
        var files = await FindAsync("OrderView", "Shop/Views/OrderView.xaml");
        await (Script with { View = "Shop/OrderView.xaml" }).SaveAsync(files.Script);
        Assert.Equal(files, await FindAsync("OrderView", "Shop/Views/OrderView.xaml"));
        Assert.Equal(files, await FindAsync("OrderView", "Shop/MainWindow.xaml", "Shop.OrderView"));
        Assert.Equal("Admin.OrderView", (await FindAsync("OrderView", "Admin/MainWindow.xaml", "Admin.OrderView", "Admin")).Name);
    }

    [Fact]
    public async Task ControlsOfOneNameAreToldApartByTheirNamespace()
    {
        var files = await FindAsync("Rating", "Shop/MainWindow.xaml", "Shop.Rating");
        await (Script with { View = "Shop/MainWindow.xaml", Control = "Shop.Rating" }).SaveAsync(files.Script);
        // Shown from another view it is still the same control.
        Assert.Equal(files, await FindAsync("Rating", "Shop/OrderView.xaml", "Shop.Rating"));
        Assert.Equal("Shop.Old.Rating", (await FindAsync("Rating", "Shop/MainWindow.xaml", "Shop.Old.Rating")).Name);
        await File.WriteAllTextAsync(files.Script, "{");
        Assert.Equal(files, await FindAsync("Rating", "Shop/MainWindow.xaml", "Shop.Old.Rating"));
    }

    [Fact]
    public void CaptionsFollowTheStepsOfTheVideo()
    {
        string captions = UsageCaptions.Write(Script.Steps, [new(0.4, 3.25), new(3.25, 4), new(4, 6)]);
        Assert.Equal("""
            WEBVTT

            00:00:00.400 --> 00:00:03.250
            Every order starts with a name.

            00:00:04.000 --> 00:00:06.000
            Done.

            """.ReplaceLineEndings("\n"), captions);
    }

    [Fact]
    public async Task ThePageShowsTheVideoTheStepsAndThePropertiesAndKeepsWhatWasWrittenAroundThem()
    {
        var files = UsageFiles.For(_folder, "OrderView");
        Directory.CreateDirectory(files.Directory);
        foreach (string file in new[] { files.Video, files.Picture, files.Still(1), files.Still(2), files.Still(3) }) await File.WriteAllTextAsync(file, "");
        var control = new PreviewDemoDescription(1, true, "Shop.OrderView", Properties: [new("Total", "decimal", "4.50"), new("Size", "Size", "Small", ["Small", "Large"])]);
        PreviewDemoStepResult[] results = [new(0, 3), new(3, 4), new(4, 6)];

        string page = UsagePage.Write(files, Script, control, results, 66.4, null);
        Assert.Equal("""
            <!-- usage: written by WpfStudio from usage.json -->
            # Order form

            Takes one order.

            [![Order form](OrderView.png)](OrderView.mp4)

            [Watch how it is used](OrderView.mp4) (1:06)

            ## Step by step

            1. Every order starts with a name.

               ![Step 1](step-01.png)

            2. Done.

               ![Step 2](step-03.png)

            ## Properties

            | Name | Type | Shown here | |
            |---|---|---|---|
            | `Total` | decimal | 4.50 | The price \| with tax. |
            | `Size` | Size | Small | Small, Large |
            <!-- /usage -->

            """.ReplaceLineEndings("\n"), page);

        Assert.Equal(page, UsagePage.Write(files, Script, control, results, 66.4, page));
        string surrounded = "Intro.\n\n" + page + "\n## Notes\n\nKept.\n";
        string again = UsagePage.Write(files, Script with { Title = "Orders" }, control, results, 66.4, surrounded.ReplaceLineEndings("\r\n"));
        Assert.StartsWith("Intro.\n\n<!-- usage", again, StringComparison.Ordinal);
        Assert.Contains("\n# Orders\n", again, StringComparison.Ordinal);
        Assert.EndsWith("<!-- /usage -->\n\n## Notes\n\nKept.\n", again, StringComparison.Ordinal);
        // A page somebody else wrote is not lost either.
        Assert.EndsWith("<!-- /usage -->\n\n# Mine\n", UsagePage.Write(files, Script, null, null, 0, "# Mine\n"), StringComparison.Ordinal);
    }
}
