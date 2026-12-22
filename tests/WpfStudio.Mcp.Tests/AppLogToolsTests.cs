using System.Globalization;
using System.Text;
using System.Text.Json;
using WpfStudio.Core.AppLogs;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The log tools over real files: a solution whose app wrote a rolling Serilog file in its build output and a compact JSON file
/// in %LOCALAPPDATA%, and a folder outside the solution that holds a log the tools must not read.
/// </summary>
public sealed class AppLogToolsTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2024, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-applog-mcp-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAppLogHost _host;

    public AppLogToolsTests()
    {
        _host = new(this);
        Write(Path.Combine(Solution, "Shop", "Shop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var shop = new StringBuilder();
        for (int i = 0; i < 600; i++)
        {
            string time = Start.AddSeconds(i).ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
            if (i % 100 == 50)
                shop.Append(time).Append(" [ERR] [Shop.Payments] Payment failed for order ").Append(i).Append('\n')
                    .Append("System.InvalidOperationException: Card declined\n")
                    .Append("   at Shop.Payments.Charge(Order order) in C:\\src\\Shop\\Payments.cs:line 42\n")
                    .Append("   at Shop.Orders.Checkout.Run() in C:\\src\\Shop\\Checkout.cs:line 17\n");
            else if (i % 10 == 5) shop.Append(time).Append(" [WRN] [Shop.Orders.Checkout] Slow checkout for order ").Append(i).Append(": ").Append(i * 3).Append(" ms\n");
            else shop.Append(time).Append(" [INF] [Shop.Orders] Order ").Append(i).Append(" shipped\n");
        }
        Write(Path.Combine(Output, "logs", "shop-20241218.log"), shop.ToString(), DateTime.UtcNow.AddMinutes(-1));
        Write(Path.Combine(Output, "logs", "shop-20241217.log"), "2024-12-17 09:00:00.000 +00:00 [INF] [Shop] Started\n", DateTime.UtcNow.AddDays(-1));
        // One entry with more properties than an answer carries, and an exception longer than it keeps.
        var properties = string.Concat(Enumerable.Range(1, 30).Select(n => $",\"Field{n}\":\"value {n}\""));
        var frames = string.Concat(Enumerable.Range(1, 300).Select(n => $"\\n   at Shop.Deep.Level{n}() in C:\\\\src\\\\Shop\\\\Deep.cs:line {n}"));
        Write(Clef, $"{{\"@t\":\"2024-12-18T09:00:00Z\",\"@mt\":\"Crashed\",\"@l\":\"Fatal\",\"@x\":\"System.StackOverflowException: deep{frames}\",\"SourceContext\":\"Shop.App\"{properties}}}\n", DateTime.UtcNow.AddHours(-1));
        Write(Path.Combine(Outside, "other.log"), "2024-12-18 10:00:00.000 +00:00 [INF] Not the app's\n");
        Write(Path.Combine(Solution, "Shop", "notes.txt"), "first\nsecond\n");
    }

    private string Solution => Path.Combine(_root, "solution");
    private string Output => Path.Combine(Solution, "Shop", "bin", "Debug", "net10.0");
    private string Outside => Path.Combine(_root, "outside");
    private string Clef => Path.Combine(Outside, "local", "Shop", "trace.clef");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Write(string path, string text, DateTime? lastWriteUtc = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (lastWriteUtc is { } time) File.SetLastWriteTimeUtc(path, time);
        return path;
    }

    [Fact]
    public async Task AnAgentFindsTheAppsLogsAndReadsWhatWentWrong()
    {
        await using var test = await McpTestServer.StartAsync([new AppLogToolProvider(_host)], allowControl: false);
        var agent = await test.ConnectAsync();
        var tools = (await agent.ListToolsAsync()).Where(t => t.Name.StartsWith("logs_", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["logs_list", "logs_read"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint, t.Name));

        var list = await agent.CallAsync("logs_list");
        Assert.Equal("Shop", list.Str("project"));
        var sets = list.Items("sets").ToArray();
        Assert.Equal([("shop-*.log", "logs folder"), ("trace.clef", "%LOCALAPPDATA%")], sets.Select(s => (s.Str("name"), s.Str("origin"))));
        Assert.Equal(["shop-20241218.log", "shop-20241217.log"], sets[0].Items("files").Select(f => Path.GetFileName(f.Str("path"))));
        Assert.Equal(new FileInfo(Clef).Length, sets[1].GetProperty("size").GetInt64());
        Assert.False(sets[0].TryGetProperty("writtenThisRun", out _));
        Assert.Null(Assert.Single(_host.Asked));

        // Without a path, the newest file of the first set: the newest 100 entries, with counts of every match.
        var newest = await agent.CallAsync("logs_read");
        Assert.Equal("shop-20241218.log", Path.GetFileName(newest.Str("path")));
        Assert.Equal("Serilog text", newest.Str("format"));
        Assert.Equal((600, 600, true), (newest.GetProperty("entries").GetInt32(), newest.GetProperty("matched").GetInt32(), newest.GetProperty("truncated").GetBoolean()));
        Assert.Equal((534, 60, 6), (Count(newest, "information"), Count(newest, "warning"), Count(newest, "error")));
        var items = newest.Items("items").ToArray();
        Assert.Equal(100, items.Length);
        Assert.Equal("Order 599 shipped", items[^1].Str("message"));
        Assert.Equal(("2024-12-18 10:09:59.000 +00:00", "information", "Shop.Orders"), (items[^1].Str("time"), items[^1].Str("level"), items[^1].Str("category")));
        Assert.Contains("newest 100 of 600", newest.Str("note"));

        var errors = await agent.CallAsync("logs_read", new { minLevel = "error" });
        Assert.Equal(6, errors.GetProperty("matched").GetInt32());
        Assert.False(errors.GetProperty("truncated").GetBoolean());
        var error = errors.Items("items").First();
        Assert.Equal(("Payment failed for order 50", "Shop.Payments"), (error.Str("message"), error.Str("category")));
        Assert.Contains("Payments.cs:line 42", error.Str("exception"));
        Assert.Contains("Checkout.cs:line 17", error.Str("exception"));
        Assert.False(errors.GetProperty("levels").TryGetProperty("information", out _));

        // A category keeps those below it; text ignores case; a pattern is a .NET regular expression.
        Assert.Equal(594, Matched(await agent.CallAsync("logs_read", new { category = "Shop.Orders" })));
        Assert.Equal(60, Matched(await agent.CallAsync("logs_read", new { category = "Shop.Orders.Checkout" })));
        Assert.Equal(1, Matched(await agent.CallAsync("logs_read", new { text = "ORDER 7 shipped" })));
        Assert.Equal(60, Matched(await agent.CallAsync("logs_read", new { text = @"Order \d*7 shipped", regex = true })));
        Assert.Contains("Fix the pattern", await agent.FailAsync("logs_read", new { text = "(", regex = true }));

        // A time range, alone and with a level.
        Assert.Equal(60, Matched(await agent.CallAsync("logs_read", new { since = "2024-12-18T10:05:00Z", until = "2024-12-18T10:05:59Z" })));
        // Six warnings and the error at 10:05:50.
        Assert.Equal(7, Matched(await agent.CallAsync("logs_read", new { since = "2024-12-18T10:05:00Z", until = "2024-12-18T10:05:59Z", minLevel = "warning" })));
        var none = await agent.CallAsync("logs_read", new { since = "15m" });
        Assert.Equal(0, Matched(none));
        Assert.Empty(none.Items("items"));
        Assert.Contains("No entry matches", none.Str("note"));
        Assert.Contains("is after until", await agent.FailAsync("logs_read", new { since = "2024-12-18T11:00:00Z", until = "2024-12-18T10:00:00Z" }));
        Assert.Contains("neither an ISO 8601 time", await agent.FailAsync("logs_read", new { since = "yesterday" }));

        // This run: refused until WpfStudio has started the app, then from that moment on.
        Assert.Contains("has not started Shop", await agent.FailAsync("logs_read", new { thisRun = true }));
        _host.RunStarted = Start.AddMinutes(9);
        Assert.Equal(60, Matched(await agent.CallAsync("logs_read", new { thisRun = true })));
        Assert.True((await agent.CallAsync("logs_list")).Items("sets").First().GetProperty("writtenThisRun").GetBoolean());

        // How many: at most 500, at least 1.
        Assert.Equal(500, (await agent.CallAsync("logs_read", new { last = 1000 })).Items("items").Count());
        Assert.Single((await agent.CallAsync("logs_read", new { last = 0 })).Items("items"));

        // Groups: what repeats most, by the message with its numbers masked.
        var groups = await agent.CallAsync("logs_read", new { groups = true });
        Assert.False(groups.TryGetProperty("items", out _));
        Assert.Equal(
            [("Order {n} shipped", "information", 534), ("Slow checkout for order {n}: {n} ms", "warning", 60), ("Payment failed for order {n}", "error", 6)],
            groups.Items("groups").Select(g => (g.Str("message"), g.Str("level"), g.GetProperty("count").GetInt32())));
        var top = groups.Items("groups").First();
        Assert.Equal(("2024-12-18 10:00:00.000 +00:00", "2024-12-18 10:09:59.000 +00:00"), (top.Str("first"), top.Str("last")));
        var two = await agent.CallAsync("logs_read", new { groups = true, last = 2 });
        Assert.Equal(2, two.Items("groups").Count());
        Assert.True(two.GetProperty("truncated").GetBoolean());
        Assert.Contains("Only the 2 groups", two.Str("note"));
    }

    [Fact]
    public async Task OnlyTheAppsLogsAndFilesInTheSolutionCanBeRead()
    {
        await using var test = await McpTestServer.StartAsync([new AppLogToolProvider(_host)]);
        var agent = await test.ConnectAsync();
        string other = Path.Combine(Outside, "other.log");
        string refused = await agent.FailAsync("logs_read", new { path = other });
        Assert.Contains("is not a log file logs_list finds for Shop", refused);
        Assert.Contains("not other files on the machine", refused);
        Assert.Contains("not a log file", await agent.FailAsync("logs_read", new { path = Path.Combine("..", "outside", "other.log") }));

        // Inside the solution any file, by its path relative to the solution folder; outside it, what logs_list finds.
        var notes = await agent.CallAsync("logs_read", new { path = Path.Combine("Shop", "notes.txt") });
        Assert.Equal((2, "plain text"), (notes.GetProperty("entries").GetInt32(), notes.Str("format")));
        Assert.Equal("Crashed", (await agent.CallAsync("logs_read", new { path = Clef })).Items("items").Single().Str("message"));
        Assert.Contains("is a folder", await agent.FailAsync("logs_read", new { path = "Shop" }));
        Assert.Contains("There is no file at", await agent.FailAsync("logs_read", new { path = Path.Combine("Shop", "missing.log") }));

        // A link in the solution that leads out of it counts as where it leads.
        string link = Path.Combine(Solution, "Shop", "linked.log");
        if (TryLinkFile(link, other)) Assert.Contains("is a link that leads to", await agent.FailAsync("logs_read", new { path = link }));

        // A link among the app's logs is not one of them: the search leaves it out, so its name can't open the file it leads to.
        string logsLink = Path.Combine(Output, "logs", "linked.log");
        if (TryLinkFile(logsLink, other)) Assert.Contains("is a link that leads to", await agent.FailAsync("logs_read", new { path = logsLink }));

        Assert.Contains("No project of the open solution is named 'Nope'", await agent.FailAsync("logs_list", new { project = "Nope" }));
        Assert.Contains("is not a level", await agent.FailAsync("logs_read", new { minLevel = "loud" }));
        Assert.Contains("longer than 500 characters", await agent.FailAsync("logs_read", new { text = new string('x', 501) }));
        Assert.Contains("longer than 1,000 characters", await agent.FailAsync("logs_read", new { path = new string('x', 1001) }));
        Assert.Contains("longer than 300 characters", await agent.FailAsync("logs_list", new { project = new string('x', 301) }));
        string since = await agent.FailAsync("logs_read", new { since = new string('7', 400) });
        Assert.Contains("is neither an ISO 8601 time", since);
        Assert.True(since.Length < 400, "The refusal repeats only the start of a long value.");
    }

    [Fact]
    public async Task LongEntriesAreCutAndTheAnswerSaysSo()
    {
        await using var test = await McpTestServer.StartAsync([new AppLogToolProvider(_host)]);
        var agent = await test.ConnectAsync();
        var crash = await agent.CallAsync("logs_read", new { path = Clef });
        var entry = crash.Items("items").Single();
        Assert.Equal(("fatal", "Shop.App"), (entry.Str("level"), entry.Str("category")));
        Assert.StartsWith("System.StackOverflowException: deep", entry.Str("exception"));
        Assert.InRange(entry.Str("exception").Length, AppLogTools.MostException, AppLogTools.MostException + 40);
        Assert.Contains("more characters)", entry.Str("exception"));
        Assert.Equal(AppLogTools.MostProperties, entry.GetProperty("properties").EnumerateObject().Count());
        Assert.True(crash.GetProperty("truncated").GetBoolean());
        Assert.Contains("were cut", crash.Str("note"));

        // A hundred long messages do not fit one answer: the newest are kept, and the answer says how many were left out.
        var lines = Enumerable.Range(0, 100).Select(i => $"2024-12-18 10:00:{i % 60:00}.000 +00:00 [INF] Payload {i} {new string('x', 4000)}\n");
        Write(Path.Combine(Solution, "Shop", "long.log"), string.Concat(lines));
        var full = await agent.CallAsync("logs_read", new { path = Path.Combine("Shop", "long.log") });
        var kept = full.Items("items").ToArray();
        Assert.InRange(kept.Length, 2, 60);
        Assert.StartsWith("Payload 99 ", kept[^1].Str("message"));
        Assert.True(full.GetProperty("truncated").GetBoolean());
        Assert.Contains($"{100 - kept.Length} more of the requested entries were left out", full.Str("note"));
        Assert.True(full.GetRawText().Length < AppLogTools.Budget + 50_000);
    }

    [Fact]
    public void AFileLargerThanTheLimitIsReadFromItsEnd()
    {
        string path = Write(Path.Combine(Solution, "Shop", "big.log"),
            string.Concat(Enumerable.Range(0, 2000).Select(i => $"2024-12-18 10:00:00.000 +00:00 [INF] Line {i}\n")));
        var result = AppLogTools.ReadFile(path, new AppLogQuery(), 10, groups: false, CancellationToken.None, mostBytes: 8192);
        Assert.True(result.Truncated);
        Assert.InRange(result.Entries, 100, 300);
        Assert.Equal("Line 1999", result.Items![^1].Message);
        Assert.Equal(2000, result.Items[^1].Line);
        Assert.Contains("only its last 8 KB were read", result.Note);
    }

    private static int Count(JsonElement result, string level) => result.GetProperty("levels").TryGetProperty(level, out var count) ? count.GetInt32() : 0;

    private static int Matched(JsonElement result) => result.GetProperty("matched").GetInt32();

    /// <summary>A file link, where this process may make one; Windows lets only an elevated process or Developer Mode do so.</summary>
    private static bool TryLinkFile(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The IDE's side: the logs of the one project, Shop, found by the real search in the test's folder.</summary>
    private sealed class FakeAppLogHost(AppLogToolsTests test) : IAppLogHost
    {
        public DateTimeOffset? RunStarted { get; set; }
        public List<string?> Asked { get; } = [];

        public Task<AppLogSources> FindLogsAsync(string? project, CancellationToken cancellationToken)
        {
            lock (Asked) Asked.Add(project);
            if (project is not (null or "Shop")) throw new InvalidOperationException($"No project of the open solution is named '{project}'. Its projects are: Shop.");
            var info = new AppLogProjectInfo(Path.Combine(test.Solution, "Shop", "Shop.csproj"), "Shop", OutputFolder: null,
                LocalAppData: Path.Combine(test.Outside, "local"), AppData: Path.Combine(test.Outside, "roaming"));
            return Task.FromResult(new AppLogSources("Shop", test.Solution, AppLogDiscovery.Find(info, RunStarted, cancellationToken), RunStarted));
        }
    }
}
