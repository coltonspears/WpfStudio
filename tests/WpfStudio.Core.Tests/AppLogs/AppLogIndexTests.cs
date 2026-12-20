using System.Text;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.Core.Tests.AppLogs;

/// <summary>Indexing a log file as it grows, is truncated or replaced, and searching and grouping its entries.</summary>
public sealed class AppLogIndexTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-applog-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static void Append(string path, string text)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes);
    }

    private static string Serilog(int second, string level, string message) => $"2024-05-01 12:00:{second:00}.000 +00:00 [{level}] {message}\n";

    [Fact]
    public void IndexesEntriesWithTheirLinesOffsetsLevelsAndContinuationLines()
    {
        string text = "=== banner ===\n" + Serilog(0, "INF", "Started") + Serilog(1, "ERR", "Failed") + "System.Exception: x\r\n   at A.B()\n" + Serilog(2, "WRN", "Careful");
        var index = new AppLogIndex(Write("app.log", text));
        var change = index.Update();
        Assert.True(change.Reset);
        Assert.Equal(AppLogFormat.SerilogText, index.Format);
        Assert.Equal(4, index.Count);
        Assert.Equal([1, 2, 3, 6], Enumerable.Range(0, 4).Select(i => index[i].Line));
        Assert.Equal([AppLogLevel.Information, AppLogLevel.Information, AppLogLevel.Error, AppLogLevel.Warning], Enumerable.Range(0, 4).Select(i => index[i].Level));
        Assert.False(index[0].HasTime);
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 12, 0, 1, TimeSpan.Zero), index[2].Time);

        var error = index.Read(2);
        Assert.Equal("Failed", error.Message);
        Assert.Equal("System.Exception: x\n   at A.B()", error.Exception);
        Assert.Equal(index[2].Offset, error.Offset);
        Assert.Equal("=== banner ===", index.Read(0).Message);
        Assert.Equal([0, 0, 2, 1, 1, 0], index.LevelCounts());
    }

    [Fact]
    public void FollowsGrowthFromTheLastOffsetIncludingLinesThatContinueTheLastEntry()
    {
        string path = Write("app.log", Serilog(0, "INF", "One"));
        var index = new AppLogIndex(path);
        index.Update();
        Assert.Equal(1, index.Count);

        Assert.Equal(new AppLogIndexChange(false, 1, 1, null), index.Update());

        Append(path, Serilog(1, "ERR", "Two"));
        var grew = index.Update();
        Assert.False(grew.Reset);
        Assert.Equal((1, 2), (grew.FirstChanged, grew.Count));

        // An exception written after its entry's head makes that entry longer, not a new one.
        Append(path, "System.Exception: late\n");
        var longer = index.Update();
        Assert.Equal((1, 2), (longer.FirstChanged, longer.Count));
        Assert.Equal("System.Exception: late", index.Read(1).Exception);
    }

    [Fact]
    public void AnUnfinishedLastLineIsReadAndReadAgainWhenItsEndArrives()
    {
        string path = Write("app.log", Serilog(0, "INF", "One") + "2024-05-01 12:00:01.000 +00:00 [WRN] Tw");
        var index = new AppLogIndex(path);
        index.Update();
        Assert.Equal(2, index.Count);
        Assert.Equal("Tw", index.Read(1).Message);

        Append(path, "o\n");
        var change = index.Update();
        Assert.Equal((1, 2), (change.FirstChanged, change.Count));
        Assert.Equal(AppLogLevel.Warning, index[1].Level);
        Assert.Equal("Two", index.Read(1).Message);
        Assert.Equal(2, index[1].Line);

        // A head cut before its level is not an entry yet: it is read as part of the last one until its end arrives.
        Append(path, "2024-05-01 12:00:02.000 +00:00 [ER");
        Assert.Equal(2, index.Update().Count);
        Append(path, "R] Three\n");
        var finished = index.Update();
        Assert.Equal((1, 3), (finished.FirstChanged, finished.Count));
        Assert.Equal("Two", index.Read(1).Message);
        Assert.Equal(AppLogLevel.Error, index[2].Level);
        Assert.Equal([0, 0, 1, 1, 1, 0], index.LevelCounts());
    }

    [Fact]
    public void TruncationAndReplacementStartAgainCleanly()
    {
        string path = Write("app.log", Serilog(0, "INF", "One") + Serilog(1, "INF", "Two") + Serilog(2, "INF", "Three"));
        var index = new AppLogIndex(path);
        index.Update();
        Assert.Equal(3, index.Count);

        File.WriteAllText(path, Serilog(5, "ERR", "After truncation"));
        var truncated = index.Update();
        Assert.True(truncated.Reset);
        Assert.Contains("truncated", truncated.Reason, StringComparison.Ordinal);
        Assert.Equal(1, index.Count);
        Assert.Equal("After truncation", index.Read(0).Message);
        Assert.Equal(1, index.Generation);

        // A rolling logger moves the file away and starts a new one, which may soon be longer than the old.
        File.Move(path, path + ".1");
        Write("app.log", Serilog(9, "WRN", "New file, first entry with a longer text") + Serilog(10, "INF", "Second"));
        var replaced = index.Update();
        Assert.True(replaced.Reset);
        Assert.Contains("replaced", replaced.Reason, StringComparison.Ordinal);
        Assert.Equal(2, index.Count);
        Assert.Equal(AppLogLevel.Warning, index[0].Level);
        Assert.Equal([0, 0, 1, 1, 0, 0], index.LevelCounts());
    }

    [Fact]
    public void AReplacementThatBeginsWithTheSameBytesIsToldByTheBytesReadLast()
    {
        // Logs without times often open with the same banner, so a new file can begin as the old one did and already be as long.
        const string banner = "info: Microsoft.Hosting.Lifetime[0]\n      Application started. Press Ctrl+C to shut down.\n";
        string path = Write("app.log", banner + "info: Shop.Orders[0]\n      Order 1 placed\n");
        var index = new AppLogIndex(path);
        index.Update();
        Assert.Equal(2, index.Count);

        File.Move(path, path + ".1");
        Write("app.log", banner + "fail: Shop.Orders[0]\n      Order 2 failed\n" + "info: Shop.Orders[0]\n      Order 3 placed\n");
        var replaced = index.Update();
        Assert.True(replaced.Reset);
        Assert.Contains("replaced", replaced.Reason, StringComparison.Ordinal);
        Assert.Equal(3, index.Count);
        Assert.Equal(AppLogLevel.Error, index[1].Level);
        Assert.Equal("Order 2 failed", index.Read(1).Message);

        // Growth alone keeps what was read.
        Append(path, "info: Shop.Orders[0]\n      Order 4 placed\n");
        var grown = index.Update();
        Assert.False(grown.Reset);
        Assert.Equal(4, index.Count);
    }

    [Fact]
    public void AnEmptyFileLearnsItsFormatWhenLinesArrive()
    {
        string path = Write("app.clef", "");
        var index = new AppLogIndex(path);
        Assert.Equal(0, index.Update().Count);
        Append(path, "{\"@t\":\"2024-05-01T10:00:00Z\",\"@mt\":\"Hi {Name}\",\"Name\":\"Ada\",\"SourceContext\":\"Shop\"}\n");
        var change = index.Update();
        Assert.True(change.Reset);
        Assert.Equal(AppLogFormat.Clef, index.Format);
        Assert.Equal("Hi \"Ada\"", index.Read(0).Message);
        Assert.Equal("Shop", index.CategoryName(index[0].Category));
    }

    [Fact]
    public void AFileHeldOpenByItsWriterIsReadWhileItWrites()
    {
        string path = Path.Combine(_folder, "held.log");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer.Write(Encoding.UTF8.GetBytes(Serilog(0, "INF", "One")));
        writer.Flush();
        var index = new AppLogIndex(path);
        Assert.Equal(1, index.Update().Count);
        writer.Write(Encoding.UTF8.GetBytes(Serilog(1, "INF", "Two")));
        writer.Flush();
        Assert.Equal(2, index.Update().Count);
    }

    [Fact]
    public void AHugeFileIsReadFromNearItsEndWithItsLineNumbersKept()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 200; i++) text.Append(Serilog(i % 60, "INF", "Line " + i.ToString("000", System.Globalization.CultureInfo.InvariantCulture)));
        string path = Write("big.log", text.ToString());
        var index = new AppLogIndex(path, maxBytes: 2048);
        index.Update();
        Assert.True(index.StartOffset > 0);
        Assert.True(index.Count < 200);
        var last = index.Read(index.Count - 1);
        Assert.Equal("Line 199", last.Message);
        Assert.Equal(200, last.Line);
    }

    [Fact]
    public void SearchFiltersByLevelCategoryTextRegexTimeAndGroupAndCountsLevelsUnderTheOtherFilters()
    {
        string text = string.Concat(
            "{\"@t\":\"2024-05-01T10:00:00Z\",\"@mt\":\"Order {Id} failed\",\"Id\":1,\"@l\":\"Error\",\"SourceContext\":\"Shop.Orders.Checkout\"}\n",
            "{\"@t\":\"2024-05-01T10:01:00Z\",\"@mt\":\"Order {Id} failed\",\"Id\":2,\"@l\":\"Error\",\"SourceContext\":\"Shop.Orders\"}\n",
            "{\"@t\":\"2024-05-01T10:02:00Z\",\"@mt\":\"Cache warm\",\"SourceContext\":\"Shop.Cache\"}\n",
            "{\"@t\":\"2024-05-01T10:03:00Z\",\"@mt\":\"Slow call to {Url}\",\"Url\":\"/pay\",\"@l\":\"Warning\",\"SourceContext\":\"Shop.Http\"}\n",
            "{\"@t\":\"2024-05-01T10:04:00Z\",\"@mt\":\"Order {Id} failed\",\"Id\":3,\"@l\":\"Fatal\",\"@x\":\"System.Exception: card declined\",\"SourceContext\":\"Shop.Orders\"}\n");
        var index = new AppLogIndex(Write("app.clef", text));
        index.Update();

        Assert.Equal([0, 1, 4], AppLogSearch.Run(index, new() { Category = "shop.orders" }).Positions);
        Assert.Equal([0, 1, 3, 4], AppLogSearch.Run(index, new() { Levels = AppLogQuery.From(AppLogLevel.Warning) }).Positions);
        var errorsOnly = AppLogSearch.Run(index, new() { Levels = new HashSet<AppLogLevel> { AppLogLevel.Error } });
        Assert.Equal([0, 1], errorsOnly.Positions);
        Assert.Equal([0, 0, 1, 1, 2, 1], errorsOnly.LevelCounts);
        Assert.Equal([4], AppLogSearch.Run(index, new() { Text = "CARD DECLINED" }).Positions);
        Assert.Equal([3], AppLogSearch.Run(index, new() { Text = "/pay" }).Positions);
        Assert.Equal([0, 1], AppLogSearch.Run(index, new() { Text = @"Order [12]\b", IsRegex = true }).Positions);
        Assert.Equal([1, 2, 3], AppLogSearch.Run(index, new() { Since = new DateTimeOffset(2024, 5, 1, 10, 1, 0, TimeSpan.Zero), Until = new DateTimeOffset(2024, 5, 1, 12, 3, 0, TimeSpan.FromHours(2)) }).Positions);
        Assert.Equal([0, 1, 4], AppLogSearch.Run(index, new() { GroupKey = "Order {Id} failed" }).Positions);
        // From a position: what a follow pass filters after the file grew.
        Assert.Equal([4], AppLogSearch.Run(index, new() { Category = "Shop.Orders" }, from: 2).Positions);
        Assert.NotNull(AppLogSearch.PatternProblem("(unclosed"));
        Assert.ThrowsAny<ArgumentException>(() => AppLogSearch.Run(index, new() { Text = "(unclosed", IsRegex = true }));

        var groups = AppLogSearch.Group(index.Read(Enumerable.Range(0, index.Count)));
        Assert.Equal("Order {Id} failed", groups[0].Key);
        Assert.Equal((3, AppLogLevel.Fatal, 4), (groups[0].Count, groups[0].Level, groups[0].Sample));
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 10, 0, 0, TimeSpan.Zero), groups[0].First);
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 10, 4, 0, TimeSpan.Zero), groups[0].Last);
        Assert.Equal(3, groups.Count);
        Assert.Single(AppLogSearch.Group(index.Read(Enumerable.Range(0, index.Count)), most: 1));
    }

    [Fact]
    public void ARegexThatRunsTooLongCountsAsNotMatching()
    {
        var index = new AppLogIndex(Write("slow.log", Serilog(0, "INF", new string('a', 5000) + "!")));
        index.Update();
        var matches = AppLogSearch.Run(index, new() { Text = "^(a+)+$", IsRegex = true, RegexTimeout = TimeSpan.FromMilliseconds(1) });
        Assert.Empty(matches.Positions);
        Assert.Equal(1, matches.TimedOut);
    }

    [Fact]
    public void GroupsOfMessagesWithoutTemplatesMaskTheirValues()
    {
        var index = new AppLogIndex(Write("app.log", Serilog(0, "INF", "User 17 logged in") + Serilog(1, "INF", "User 42 logged in") + Serilog(2, "ERR", "Disk full")));
        index.Update();
        var groups = AppLogSearch.Group(index.Read(Enumerable.Range(0, index.Count)));
        Assert.Equal(("User {n} logged in", 2), (groups[0].Key, groups[0].Count));
        Assert.Equal(("Disk full", 1, AppLogLevel.Error), (groups[1].Key, groups[1].Count, groups[1].Level));
    }
}

/// <summary>Measures the process's memory, so nothing else may run beside it.</summary>
[CollectionDefinition(nameof(AppLogMemory), DisableParallelization = true)]
public sealed class AppLogMemory;

[Collection(nameof(AppLogMemory))]
public sealed class AppLogLargeFileTests
{
    /// <summary>
    /// A 50 MB file is indexed without keeping its messages: the index of ~350,000 entries keeps 32 bytes each, while the messages
    /// as strings would take about twice the file's size. No time is measured.
    /// </summary>
    [Fact]
    public void FiftyMegabytesIndexWithoutKeepingTheirText()
    {
        string folder = Directory.CreateTempSubdirectory("wpfstudio-applog-big-").FullName;
        try
        {
            string path = Path.Combine(folder, "big.log");
            const long size = 50L * 1024 * 1024;
            int lines = 0;
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16))
            {
                long written = 0;
                string[] categories = ["Shop.Orders", "Shop.Cache", "Shop.Http.Client", "Shop.Db"];
                while (written < size)
                {
                    string line = $"2024-05-01 12:{lines / 60 % 60:00}:{lines % 60:00}.{lines % 1000:000} +00:00 [{(lines % 50 == 0 ? "ERR" : "INF")}] [{categories[lines % 4]}] Request {lines} handled for customer {lines * 7 % 1000} in {lines % 300} ms with some more words to make a realistic line";
                    writer.Write(line);
                    writer.Write('\n');
                    written += line.Length + 1;
                    lines++;
                    if (lines % 1000 == 0)
                    {
                        writer.Write("System.Exception: sample\n   at Shop.A.B() in C:\\src\\Shop\\A.cs:line 1\n");
                        written += 70;
                    }
                }
            }

            long before = GC.GetTotalMemory(forceFullCollection: true);
            var index = new AppLogIndex(path);
            index.Update();
            long retained = GC.GetTotalMemory(forceFullCollection: true) - before;

            Assert.Equal(lines, index.Count);
            Assert.Equal(4, index.Categories().Count);
            Assert.True(retained < size / 2, $"The index of {index.Count:N0} entries keeps {retained:N0} bytes, more than half of the {size:N0}-byte file.");
            Assert.Equal(lines / 50 + (lines % 50 == 0 ? 0 : 1), index.LevelCounts()[(int)AppLogLevel.Error]);
            var last = index.Read(index.Count - 1);
            Assert.StartsWith($"Request {lines - 1} handled", last.Message, StringComparison.Ordinal);
            GC.KeepAlive(index);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
