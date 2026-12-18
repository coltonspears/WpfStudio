using WpfStudio.Core.AppLogs;

namespace WpfStudio.Core.Tests.AppLogs;

/// <summary>Each format the log viewer reads, its detection from a file's first lines, templates, masking and stack frames.</summary>
public sealed class AppLogFormatTests
{
    private static AppLogEntry Parse(AppLogFormat format, string text) => AppLogParser.Parse(format, text.ReplaceLineEndings("\n"), 0, 1, 0, text.Length);

    [Fact]
    public void SerilogTextReadsTimeOffsetLevelSourceContextAndAMultiLineException()
    {
        var entry = Parse(AppLogFormat.SerilogText, """
            2024-05-01 12:00:00.123 +02:00 [ERR] [Shop.Orders.Checkout] Payment failed for order 42
            System.InvalidOperationException: The card was declined
               at Shop.Orders.Checkout.PayAsync(Order order) in C:\src\Shop\Orders\Checkout.cs:line 87
               at Shop.Orders.Checkout.RunAsync() in C:\src\Shop\Orders\Checkout.cs:line 40
            """);
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 12, 0, 0, 123, TimeSpan.FromHours(2)), entry.Time);
        Assert.True(entry.TimeHasOffset);
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("Shop.Orders.Checkout", entry.Category);
        Assert.Equal("Payment failed for order 42", entry.Message);
        Assert.StartsWith("System.InvalidOperationException: The card was declined\n   at Shop.Orders.Checkout.PayAsync", entry.Exception);
        Assert.EndsWith("Checkout.cs:line 40", entry.Exception);
        Assert.False(entry.IsJson);
    }

    [Fact]
    public void SerilogTextKeepsAMessageOfSeveralLinesApartFromItsException()
    {
        var entry = Parse(AppLogFormat.SerilogText, """
            2024-05-01 12:00:00.123 +00:00 [WRN] Slow query
            SELECT * FROM Orders
            System.TimeoutException: Took too long
            """);
        Assert.Equal("Slow query\nSELECT * FROM Orders", entry.Message);
        Assert.Equal("System.TimeoutException: Took too long", entry.Exception);
        Assert.Null(entry.Category);
    }

    [Fact]
    public void MelSimpleReadsTheHeadTheIndentedMessageTheEventIdAndTheException()
    {
        var entry = Parse(AppLogFormat.MelSimple, """
            fail: Shop.Worker[12]
                  Something failed while saving
                  System.IO.IOException: Disk full
                     at Shop.Worker.Save() in /src/Shop/Worker.cs:line 12
            """);
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("Shop.Worker", entry.Category);
        Assert.Equal("12", entry.EventId);
        Assert.Null(entry.Time);
        Assert.Equal("Something failed while saving", entry.Message);
        Assert.Equal("System.IO.IOException: Disk full\n   at Shop.Worker.Save() in /src/Shop/Worker.cs:line 12", entry.Exception);
        Assert.Contains(entry.Properties, p => p is { Name: "EventId", Value: "12" });
    }

    [Fact]
    public void MelSimpleAcceptsATimestampAndASingleLineMessage()
    {
        var entry = Parse(AppLogFormat.MelSimple, "2024-05-01 08:30:00 crit: Microsoft.Hosting.Lifetime[0] Application is shutting down");
        Assert.Equal(AppLogLevel.Fatal, entry.Level);
        Assert.Equal("Microsoft.Hosting.Lifetime", entry.Category);
        Assert.Equal("Application is shutting down", entry.Message);
        // No zone was written: the clock time is kept as written, in this machine's zone.
        Assert.Equal(new DateTime(2024, 5, 1, 8, 30, 0), entry.Time!.Value.DateTime);
        Assert.False(entry.TimeHasOffset);
    }

    [Fact]
    public void PipeLayoutsReadLevelLoggerAndMessageWithExtraColumns()
    {
        var plain = Parse(AppLogFormat.Pipe, "2024-05-01 12:00:00.1234|INFO|Shop.Startup|Started in 1.2 s");
        Assert.Equal(AppLogLevel.Information, plain.Level);
        Assert.Equal("Shop.Startup", plain.Category);
        Assert.Equal("Started in 1.2 s", plain.Message);
        Assert.Equal(new DateTime(2024, 5, 1, 12, 0, 0).AddTicks(1_234_000), plain.Time!.Value.DateTime);

        var threaded = Parse(AppLogFormat.Pipe, """
            2024-05-01 12:00:01.0000|7|WARN|Shop.Cache|Cache miss for key|user:17
            System.Collections.Generic.KeyNotFoundException: not there
            """);
        Assert.Equal(AppLogLevel.Warning, threaded.Level);
        Assert.Equal("Shop.Cache", threaded.Category);
        Assert.Equal("Cache miss for key|user:17", threaded.Message);
        Assert.Equal("System.Collections.Generic.KeyNotFoundException: not there", threaded.Exception);
    }

    [Fact]
    public void GenericTextFindsTheLevelByWordAndKeepsTheRestAsTheMessage()
    {
        var entry = Parse(AppLogFormat.GenericText, "[2024-05-01T12:00:00Z] WARNING disk almost full");
        Assert.Equal(AppLogLevel.Warning, entry.Level);
        Assert.Equal(TimeSpan.Zero, entry.Time!.Value.Offset);
        Assert.Equal("WARNING disk almost full", entry.Message);
        Assert.Equal(AppLogLevel.Information, Parse(AppLogFormat.GenericText, "2024-05-01 12:00:00 nothing to see").Level);
        Assert.Equal(AppLogLevel.Error, Parse(AppLogFormat.GenericText, "2024-05-01 12:00:00 | error | boom").Level);
        // Only whole level words count.
        Assert.Equal(AppLogLevel.Information, Parse(AppLogFormat.GenericText, "2024-05-01 12:00:00 error-handling was configured").Level);
    }

    [Fact]
    public void ClefRendersTheTemplateWhenTheMessageIsMissingAndDefaultsToInformation()
    {
        var entry = Parse(AppLogFormat.Clef, """{"@t":"2024-05-01T10:00:00.5000000Z","@mt":"Order {OrderId} for {Customer} took {Elapsed:0.0} ms","OrderId":42,"Customer":"Ada","Elapsed":12.345,"SourceContext":"Shop.Orders","@i":"a1b2c3d4"}""");
        Assert.Equal(AppLogLevel.Information, entry.Level);
        Assert.Equal("Order 42 for \"Ada\" took 12.3 ms", entry.Message);
        Assert.Equal("Order {OrderId} for {Customer} took {Elapsed:0.0} ms", entry.Template);
        Assert.Equal("Shop.Orders", entry.Category);
        Assert.Equal("a1b2c3d4", entry.EventId);
        Assert.Equal(new DateTimeOffset(2024, 5, 1, 10, 0, 0, 500, TimeSpan.Zero), entry.Time);
        Assert.True(entry.IsJson);
        Assert.Equal(["OrderId", "Customer", "Elapsed"], entry.Properties.Select(p => p.Name));
    }

    [Fact]
    public void ClefKeepsTheRenderedMessageTheLevelAndTheException()
    {
        var entry = Parse(AppLogFormat.Clef, """{"@t":"2024-05-01T10:00:00Z","@m":"Boom","@mt":"Boom","@l":"Fatal","@x":"System.Exception: Boom\r\n   at A.B() in C:\\a\\B.cs:line 3","@@weird":1}""");
        Assert.Equal(AppLogLevel.Fatal, entry.Level);
        Assert.Equal("Boom", entry.Message);
        Assert.Equal("System.Exception: Boom\r\n   at A.B() in C:\\a\\B.cs:line 3", entry.Exception);
        Assert.Contains(entry.Properties, p => p is { Name: "@weird", Value: "1" });
    }

    [Fact]
    public void SerilogJsonFormatterReadsItsNamesAndTheSourceContextAmongItsProperties()
    {
        var entry = Parse(AppLogFormat.SerilogJson, """{"Timestamp":"2024-05-01T12:00:00.0000000+02:00","Level":"Warning","MessageTemplate":"Retry {Attempt}","Properties":{"Attempt":3,"SourceContext":"Shop.Http"}}""");
        Assert.Equal(AppLogLevel.Warning, entry.Level);
        Assert.Equal("Retry 3", entry.Message);
        Assert.Equal("Shop.Http", entry.Category);
        Assert.Equal(TimeSpan.FromHours(2), entry.Time!.Value.Offset);
    }

    [Fact]
    public void MelJsonReadsItsNamesTheOriginalFormatAndTheScopes()
    {
        var entry = Parse(AppLogFormat.MelJson, """{"Timestamp":"2024-05-01 12:00:00Z","EventId":7,"LogLevel":"Critical","Category":"Shop.Db","Message":"Lost the connection to db1","Exception":"System.Data.DataException: gone","State":{"Message":"Lost the connection to db1","Server":"db1","{OriginalFormat}":"Lost the connection to {Server}"},"Scopes":[{"RequestId":"r-1"},"plain scope"]}""");
        Assert.Equal(AppLogLevel.Fatal, entry.Level);
        Assert.Equal("Shop.Db", entry.Category);
        Assert.Equal("Lost the connection to db1", entry.Message);
        Assert.Equal("Lost the connection to {Server}", entry.Template);
        Assert.Equal("System.Data.DataException: gone", entry.Exception);
        Assert.Equal("7", entry.EventId);
        Assert.Equal(["Server", "RequestId", "Scope[1]"], entry.Properties.Select(p => p.Name));
    }

    [Fact]
    public void GenericJsonUsesCommonNamesInAnyCaseAndPinoNumbers()
    {
        var entry = Parse(AppLogFormat.GenericJson, """{"TIME":1714557600000,"level":50,"msg":"request failed","logger":"api","err":"Error: x","route":"/orders"}""");
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("request failed", entry.Message);
        Assert.Equal("api", entry.Category);
        Assert.Equal("Error: x", entry.Exception);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1714557600000), entry.Time);
        Assert.Equal([new AppLogProperty("route", "/orders")], entry.Properties);
    }

    [Fact]
    public void PropertiesAreBounded()
    {
        var fields = string.Join(",", Enumerable.Range(0, AppLogJson.MaxProperties + 5).Select(i => $"\"P{i}\":{i}"));
        string longValue = new('x', AppLogJson.MaxPropertyValue + 10);
        var entry = Parse(AppLogFormat.Clef, $$"""{"@t":"2024-05-01T10:00:00Z","@m":"m","Long":"{{longValue}}",{{fields}}}""");
        Assert.Equal(AppLogJson.MaxProperties + 1, entry.Properties.Count);
        Assert.Equal("6 more properties are not shown", entry.Properties[^1].Value);
        Assert.EndsWith("… (10 more characters)", entry.Properties[0].Value);
    }

    [Fact]
    public void ALineThatIsNotJsonInAJsonFileIsAPlainEntry()
    {
        var entry = Parse(AppLogFormat.Clef, "Unhandled exception. System.Exception: crash ERROR");
        Assert.False(entry.IsJson);
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("Unhandled exception. System.Exception: crash ERROR", entry.Message);
    }

    [Theory]
    [InlineData(AppLogFormat.SerilogText, "2024-05-01 12:00:00.123 +02:00 [INF] Started\n2024-05-01 12:00:01.000 +02:00 [ERR] Failed\nSystem.Exception: x\n   at A.B()")]
    [InlineData(AppLogFormat.MelSimple, "info: Shop.Program[0]\n      Started\nwarn: Shop.Program[1]\n      Careful")]
    [InlineData(AppLogFormat.Pipe, "2024-05-01 12:00:00.1234|INFO|Shop|Started\n2024-05-01 12:00:00.2234|ERROR|Shop|Failed")]
    [InlineData(AppLogFormat.GenericText, "2024-05-01 12:00:00,123 main INFO Started\n2024-05-01 12:00:01,000 main ERROR Failed")]
    [InlineData(AppLogFormat.Clef, "{\"@t\":\"2024-05-01T10:00:00Z\",\"@mt\":\"Hi\"}\n{\"@t\":\"2024-05-01T10:00:01Z\",\"@mt\":\"Bye\",\"@l\":\"Warning\"}")]
    [InlineData(AppLogFormat.SerilogJson, "{\"Timestamp\":\"2024-05-01T10:00:00Z\",\"Level\":\"Information\",\"MessageTemplate\":\"Hi\"}")]
    [InlineData(AppLogFormat.MelJson, "{\"Timestamp\":\"2024-05-01T10:00:00Z\",\"EventId\":0,\"LogLevel\":\"Information\",\"Category\":\"A\",\"Message\":\"Hi\",\"State\":{}}")]
    [InlineData(AppLogFormat.GenericJson, "{\"time\":\"2024-05-01T10:00:00Z\",\"level\":\"info\",\"msg\":\"Hi\"}")]
    [InlineData(AppLogFormat.Plain, "Just some words\nand some more")]
    public void DetectionNamesEachFormat(AppLogFormat expected, string sample) => Assert.Equal(expected, AppLogFormatDetector.Detect(sample.Split('\n')));

    [Fact]
    public void DetectionToleratesABannerGarbageAndMixedLines()
    {
        string[] serilogWithGarbage =
        [
            "=== Shop 1.0 starting ===", "",
            "2024-05-01 12:00:00.123 +02:00 [INF] Started", "2024-05-01 12:00:01.123 +02:00 [INF] Ready",
            "\u0001\u0002 binary junk", "2024-05-01 12:00:02.123 +02:00 [WRN] Slow", "random line",
        ];
        Assert.Equal(AppLogFormat.SerilogText, AppLogFormatDetector.Detect(serilogWithGarbage));
        // JSON lines among a few text lines (a crash written by the runtime): JSON wins when it is most of the file.
        string[] mostlyJson = ["{\"@t\":\"2024-05-01T10:00:00Z\",\"@mt\":\"A\"}", "{\"@t\":\"2024-05-01T10:00:01Z\",\"@mt\":\"B\"}", "Unhandled exception. System.Exception: x", "{\"@t\":\"2024-05-01T10:00:02Z\",\"@mt\":\"C\"}"];
        Assert.Equal(AppLogFormat.Clef, AppLogFormatDetector.Detect(mostlyJson));
        // A broken JSON line is not JSON.
        Assert.Equal(AppLogFormat.Plain, AppLogFormatDetector.Detect(["{\"@t\":", "{not json}"]));
        Assert.Equal(AppLogFormat.Plain, AppLogFormatDetector.Detect([]));
    }

    [Fact]
    public void TemplatesRenderFormatsAlignmentLiteralsAndEscapedBraces()
    {
        var properties = System.Text.Json.JsonDocument.Parse("""{"Name":"Ada","Count":7,"When":"2024-05-01T10:00:00Z","Obj":{"A":1},"Flag":true}""").RootElement;
        System.Text.Json.JsonElement? Find(string name) => properties.TryGetProperty(name, out var value) ? value : null;
        Assert.Equal("Hi \"Ada\", Ada, 007, [  7], {braces}, {\"A\":1}, True, {Missing}",
            AppLogTemplate.Render("Hi {Name}, {Name:l}, {Count:000}, [{Count,3}], {{braces}}, {@Obj}, {Flag}, {Missing}", Find));
        Assert.Equal("2024-05-01", AppLogTemplate.Render("{When:yyyy-MM-dd}", Find));
        Assert.Equal(["Name", "Count", "Obj"], AppLogTemplate.Names("{Name} {{x}} {Count,3:0} {$Obj}"));
    }

    [Fact]
    public void MaskingGroupsMessagesThatDifferOnlyInTheirValues()
    {
        Assert.Equal("Order {n} failed after {n} ms for \"…\" ({guid}) at {hex}",
            AppLogTemplate.Mask("Order 17 failed after 12.5 ms for \"ada@example.org\" (3f2504e0-4f89-11d3-9a0c-0305e82c3301) at 0x7ff6a1"));
        Assert.Equal(AppLogTemplate.Mask("Order 17 failed"), AppLogTemplate.Mask("Order 42 failed"));
        Assert.NotEqual(AppLogTemplate.Mask("Order 17 failed"), AppLogTemplate.Mask("Order 17 shipped"));
        var templated = Parse(AppLogFormat.Clef, """{"@t":"2024-05-01T10:00:00Z","@mt":"Order {Id} failed","Id":5}""");
        Assert.Equal("Order {Id} failed", AppLogTemplate.GroupKey(templated));
    }

    [Fact]
    public void StackFramesKeepTheirFileAndLineAndFramesWithoutAFileStayText()
    {
        var lines = AppLogStackTrace.Parse("""
            System.InvalidOperationException: Outer
             ---> System.IO.IOException: Inner
               at Shop.Io.Read(String path) in C:\My Projects\Shop\Io.cs:line 12
               --- End of inner exception stack trace ---
               at Shop.Orders.<LoadAsync>d__4.MoveNext() in /home/me/shop/Orders.cs:line 99
               at System.Threading.Tasks.Task.Wait()
            """);
        Assert.Equal(6, lines.Count);
        Assert.False(lines[0].IsFrame);
        Assert.Equal((@"C:\My Projects\Shop\Io.cs", 12), (lines[2].File, lines[2].Line!.Value));
        Assert.Equal("Shop.Io.Read(String path)", lines[2].Method);
        Assert.False(lines[3].IsFrame);
        Assert.Equal(("/home/me/shop/Orders.cs", 99), (lines[4].File, lines[4].Line!.Value));
        Assert.True(lines[5].IsFrame);
        Assert.False(lines[5].HasSource);
        Assert.Empty(AppLogStackTrace.Parse(null));
    }

    [Fact]
    public void LevelSpellingsAndTimestampsParse()
    {
        Assert.Equal(AppLogLevel.Trace, AppLogLevels.Parse("Verbose"));
        Assert.Equal(AppLogLevel.Fatal, AppLogLevels.Parse("CRIT"));
        Assert.Equal(AppLogLevel.Error, AppLogLevels.Parse("fail"));
        Assert.Null(AppLogLevels.Parse("loud"));
        Assert.True(AppLogTextRules.TryTimestamp("2024-05-01T12:00:00.1234567-0530 rest", out var time, out bool hasOffset, out int length));
        Assert.Equal(new TimeSpan(-5, -30, 0), time.Offset);
        Assert.True(hasOffset);
        Assert.Equal("2024-05-01T12:00:00.1234567-0530".Length, length);
        Assert.False(AppLogTextRules.TryTimestamp("2024-13-01 12:00:00", out _, out _, out _));
        Assert.False(AppLogTextRules.TryTimestamp("12:00:00 INFO", out _, out _, out _));
    }
}
