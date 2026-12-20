using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Search;

namespace WpfStudio.Core.Tests;

/// <summary>Find in workspace: which files the include and exclude boxes let in, and the parallel search over them.</summary>
public sealed class WorkspaceSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-search-" + Guid.NewGuid().ToString("N"));

    public WorkspaceSearchTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("*.cs", "", "App/ViewModels/MainViewModel.cs", true)]
    [InlineData("*.cs", "", "App/Views/MainView.xaml", false)]
    [InlineData("*.cs, *.xaml", "", "App/Views/MainView.xaml", true)]
    [InlineData("*.cs; *.xaml", "", "App/Views/MainView.xaml", true)]
    [InlineData("ViewModels/**", "", "App/ViewModels/MainViewModel.cs", true)]
    [InlineData("ViewModels/**", "", "App/Views/MainView.xaml", false)]
    [InlineData("ViewModels", "", @"App\ViewModels\MainViewModel.cs", true)]
    [InlineData("/App/*.cs", "", "App/App.xaml.cs", true)]
    [InlineData("/App/*.cs", "", "Lib/App/Thing.cs", false)]
    [InlineData("/App/*.cs", "", "App/Sub/Thing.cs", false)]
    [InlineData("", "**/Generated/**", "App/Generated/Api.cs", false)]
    [InlineData("", "**/Generated/**", "App/Api.cs", true)]
    [InlineData("*.cs", "*.g.cs", "App/obj/MainView.g.cs", false)]
    [InlineData("", "", "anything.bin", true)]
    [InlineData("*.CS", "", "App/main.cs", true)]
    [InlineData("Main?iew.xaml", "", "App/Views/MainView.xaml", true)]
    [InlineData("*.csproj, *.props, *.targets", "", "Directory.Build.props", true)]
    public void IncludeAndExcludeGlobsPickFiles(string include, string exclude, string path, bool searched) =>
        Assert.Equal(searched, GlobFilter.Parse(include, exclude).Matches(path));

    [Fact]
    public void BlankBoxesLetEveryFileIn()
    {
        Assert.True(GlobFilter.Parse(" , ", null).IsEmpty);
        Assert.Equal(["*.cs", "*.xaml"], GlobFilter.Split(" *.cs ,, *.xaml ;"));
    }

    [Fact]
    public void EveryMatchOnALineIsFoundAndTheLineIsKeptWithoutItsBreak()
    {
        var pattern = new Regex("count", RegexOptions.IgnoreCase);
        var lines = TextSearch.FindIn("a.cs", "int count = Count + 1;\r\nnothing\r\ncount\r\n", pattern);
        Assert.Equal(2, lines.Count);
        Assert.Equal("int count = Count + 1;", lines[0].Text);
        Assert.Equal([new LineSpan(4, 5), new LineSpan(12, 5)], lines[0].Spans);
        Assert.Equal((3, 33), (lines[1].Line, lines[1].LineStart));
        // ^ and $ are the line's own ends, before its \r.
        Assert.Single(TextSearch.FindIn("a.cs", "x\r\ncount\r\n", new Regex("^count$")));
    }

    [Fact]
    public async Task ResultsArriveInPathOrderAndCountEveryMatch()
    {
        var files = Enumerable.Range(0, 60).Select(index => Write($"f{index:000}.cs", index % 3 == 0 ? "a hit and a hit\nno\nhit" : "nothing here")).Reverse().ToArray();
        var batches = new List<IReadOnlyList<FileMatches>>();
        var summary = await SearchAsync(files, "hit", 1000, batches);
        var reported = batches.SelectMany(batch => batch).Select(file => file.Path).ToArray();
        Assert.Equal(reported.Order(StringComparer.OrdinalIgnoreCase), reported);
        Assert.Equal(20, reported.Length);
        Assert.Equal(60, summary.FilesSearched);
        Assert.Equal((40, 60, false), (summary.Lines, summary.Matches, summary.LimitReached));
    }

    [Fact]
    public async Task TheLimitKeepsTheFirstLinesByPathAndStops()
    {
        var files = Enumerable.Range(0, 50).Select(index => Write($"f{index:000}.cs", "hit\nhit\nhit")).ToArray();
        var batches = new List<IReadOnlyList<FileMatches>>();
        var summary = await SearchAsync(files, "hit", 10, batches);
        var lines = batches.SelectMany(batch => batch).SelectMany(file => file.Lines).ToArray();
        Assert.True(summary.LimitReached);
        Assert.Equal(10, lines.Length);
        Assert.Equal(["f000.cs", "f001.cs", "f002.cs", "f003.cs"], lines.Select(line => Path.GetFileName(line.Path)).Distinct());
        Assert.Single(lines, line => line.Path.EndsWith("f003.cs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BinaryAndLargeFilesAreSkippedAndOpenBuffersWin()
    {
        var binary = Path.Combine(_root, "image.png");
        File.WriteAllBytes(binary, [0x89, 0x50, 0x00, (byte)'h', (byte)'i', (byte)'t']);
        var large = Write("big.json", new string('x', (int)TextSearch.MaximumFileLength) + "hit");
        var utf16 = Path.Combine(_root, "wide.cs");
        File.WriteAllText(utf16, "a hit", Encoding.Unicode);
        var open = Write("open.cs", "nothing on disk");
        var summary = await SearchAsync([binary, large, utf16, open], "hit", 100, [], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [open] = "hit in the editor" });
        Assert.Equal((1, 1, 2), (summary.SkippedBinary, summary.SkippedLarge, summary.FilesSearched));
        Assert.Equal(2, summary.Lines);
    }

    [Fact]
    public async Task ACancelledSearchStopsWithoutReporting()
    {
        var files = Enumerable.Range(0, 200).Select(index => Write($"c{index:000}.cs", "hit")).ToArray();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        int batches = 0;
        var search = TextSearch.SearchAsync(files, new Dictionary<string, string>(), new Regex("hit"), 10_000, _ => Interlocked.Increment(ref batches), cancel.Token, parallelism: 2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
        Assert.Equal(0, batches);
    }

    [Fact]
    public async Task ALiteralThatIsNotInTheFileSkipsMatchingIt()
    {
        var file = Write("a.cs", "Hit");
        Assert.Equal(1, (await SearchAsync([file], "hit", 10, [], literal: "hit")).Lines);
        Assert.Equal(0, (await SearchAsync([file], "zzz", 10, [], literal: "zzz")).Lines);
    }

    private static Task<TextSearchSummary> SearchAsync(IEnumerable<string> files, string text, int limit, List<IReadOnlyList<FileMatches>> batches,
        IReadOnlyDictionary<string, string>? buffers = null, string? literal = null) =>
        TextSearch.SearchAsync(files, buffers ?? new Dictionary<string, string>(), new Regex(Regex.Escape(text), RegexOptions.IgnoreCase), limit,
            batch =>
            {
                lock (batches) batches.Add(batch);
            }, CancellationToken.None, literal);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }
}
