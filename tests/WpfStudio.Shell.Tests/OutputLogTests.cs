using WpfStudio.App.Features.Output;

namespace WpfStudio.Shell.Tests;

public sealed class OutputLogTests
{
    private static OutputViewModel Pane(Action<OutputLocation>? open = null) => new(location =>
    {
        open?.Invoke(location);
        return Task.CompletedTask;
    });

    [Fact]
    public void KeepsEachSourceApartAndEverythingTogether()
    {
        var pane = Pane();
        pane.Append("compiling", OutputSources.Build);
        pane.Append("1 passed", OutputSources.Tests);
        pane.Append("compiled", OutputSources.Build);

        Assert.Equal(["All", "Build", "Tests"], pane.Logs.Select(log => log.Name));
        Assert.Equal(["compiling", "1 passed", "compiled"], Lines(pane.All));
        Assert.Equal(["compiling", "compiled"], Lines(pane.Logs[1]));
        Assert.Equal(["1 passed"], Lines(pane.Logs[2]));
    }

    [Fact]
    public void AnOperationEmptiesItsOwnLogAndLeavesTheOthers()
    {
        var pane = Pane();
        pane.Append("old build", OutputSources.Build);
        pane.Append("1 passed", OutputSources.Tests);
        pane.Begin(OutputSources.Build);

        Assert.Empty(pane.All.Text);
        Assert.Empty(pane.Logs[1].Text);
        Assert.Equal(["1 passed"], Lines(pane.Logs[2]));
        Assert.Same(pane.All, pane.Selected);
    }

    [Fact]
    public void AnOperationTakesTheReaderOfAnotherLogToItsOwn()
    {
        var pane = Pane();
        pane.Append("1 passed", OutputSources.Tests);
        pane.Selected = pane.Logs[1];
        pane.Begin(OutputSources.Build);
        Assert.Equal(OutputSources.Build, pane.Selected.Name);
    }

    [Fact]
    public void ClearingOneLogLeavesTheRest()
    {
        var pane = Pane();
        pane.Append("built", OutputSources.Build);
        pane.Append("1 passed", OutputSources.Tests);
        pane.Selected = pane.Logs[1];
        pane.ClearCommand.Execute(null);
        Assert.Empty(pane.Logs[1].Text);
        Assert.Equal(["built", "1 passed"], Lines(pane.All));

        pane.Selected = pane.All;
        pane.ClearCommand.Execute(null);
        Assert.All(pane.Logs, log => Assert.Empty(log.Text));
    }

    [Fact]
    public void HandsOverOnlyWhatWasAdded()
    {
        var log = new OutputLog("Build");
        var added = new List<string>();
        log.Appended += added.Add;
        log.Append("one");
        log.Append("two");
        Assert.Equal(["one" + Environment.NewLine, "two" + Environment.NewLine], added);
        Assert.Equal(string.Concat(added), log.Text);
    }

    [Fact]
    public void DropsTheOldestWholeLinesWhenFull()
    {
        var log = new OutputLog("Build");
        var replaced = 0;
        log.Replaced += () => replaced++;
        var line = new string('x', 9_990);
        for (var index = 0; index < 201; index++) log.Append($"{index:0000} {line}");
        Assert.Equal(1, replaced);
        Assert.InRange(log.Text.Length, OutputLog.KeptLength - 20_000, OutputLog.MaximumLength);
        Assert.Equal(line.Length, Lines(log)[0].Length - 5);
        Assert.StartsWith("0200", Lines(log)[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\src\App\Main.cs(12,34): error CS1002: ; expected [C:\src\App\App.csproj]", @"C:\src\App\Main.cs", 12, 34)]
    [InlineData(@"  C:\src\App\Main.cs(7): warning CS0168: unused", @"C:\src\App\Main.cs", 7, 1)]
    [InlineData(@"C:\src\App\View.xaml(3,5,3,9): error MC3000: bad", @"C:\src\App\View.xaml", 3, 5)]
    [InlineData(@"C:\src (old)\App\Main.cs(1,2): error CS1: x", @"C:\src (old)\App\Main.cs", 1, 2)]
    [InlineData(@"   at App.Main.Run() in C:\src\App\Main.cs:line 41", @"C:\src\App\Main.cs", 41, 1)]
    public void FindsThePlaceALineNames(string line, string path, int row, int column)
    {
        var location = OutputLocation.Find(line);
        Assert.NotNull(location);
        Assert.Equal((path, row, column), (location.Path, location.Line, location.Column));
        Assert.StartsWith(path, line.Substring(location.Start, location.Length), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Build succeeded.")]
    [InlineData(@"  App -> C:\src\App\bin\Debug\App.dll")]
    [InlineData("    0 Warning(s)")]
    public void FindsNoPlaceInOtherLines(string line) => Assert.Null(OutputLocation.Find(line));

    private static string[] Lines(OutputLog log) => log.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
