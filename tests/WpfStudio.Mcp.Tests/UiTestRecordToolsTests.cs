using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>The UI test recorder's tools over a fake IDE: no app running, the access levels, the caps, and generating code without writing a file.</summary>
public sealed class UiTestRecordToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-uitest-mcp-" + Guid.NewGuid().ToString("N"));

    public UiTestRecordToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private sealed class FakeHost(string root) : IUiTestRecordToolHost
    {
        public bool AppRunning { get; set; } = true;
        public bool Recording { get; private set; }
        public List<UiTestRecordStep> Steps { get; } = [];
        public List<string> Calls { get; } = [];
        public bool HasFlaUI { get; set; }

        public Task<string> StartAsync(bool clear, CancellationToken cancellationToken)
        {
            Calls.Add(clear ? "start, clearing" : "start");
            if (clear) Steps.Clear();
            if (!AppRunning) throw new InvalidOperationException("No application runs with inspection. Start one with Debug › Run with inspection, then record.");
            Recording = true;
            return Task.FromResult("Recording.");
        }

        public Task<UiTestRecordSnapshot> StopAsync(CancellationToken cancellationToken)
        {
            Calls.Add("stop");
            Recording = false;
            return Task.FromResult(new UiTestRecordSnapshot(false, Steps.ToArray(), Steps.Count >= 600));
        }

        public Task<UiTestRecordSnapshot> StepsAsync(CancellationToken cancellationToken) => Task.FromResult(new UiTestRecordSnapshot(Recording, Steps.ToArray()));

        public Task<UiTestRecordGenerateContext> GenerateContextAsync(string? testProject, CancellationToken cancellationToken)
        {
            Calls.Add("context " + (testProject ?? "(first)"));
            if (testProject is "Missing") throw new InvalidOperationException("No test project is named Missing.");
            return Task.FromResult(new UiTestRecordGenerateContext(Path.Combine(root, "Shop", "bin", "Shop.exe"), "Shop", "Shop.Tests", "Shop.Tests",
                UiTestRecordTestFramework.NUnit, HasFlaUI, true));
        }
    }

    private static UiTestRecordStep Step(int sequence, string kind, string id, string? value = null, string strength = UiTestRecordStrengths.Strong) =>
        new(sequence, kind, new(strength == UiTestRecordStrengths.Strong ? UiTestRecordLocatorKinds.AutomationId : UiTestRecordLocatorKinds.Text, strength, id, "Button",
            Note: strength == UiTestRecordStrengths.Weak ? "Visible text changes." : null), Value: value, Window: new("Shop", "MainWindow"));

    [Fact]
    public async Task TheReadLevelOffersOnlyTheReadingToolsAndControlAddsRecording()
    {
        var host = new FakeHost(_root);
        await using (var readOnly = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)], allowControl: false))
        {
            var agent = await readOnly.ConnectAsync();
            var tools = await agent.ListToolsAsync();
            Assert.Equal(["uitest_generate", "uitest_steps"], tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
            Assert.All(tools, tool => Assert.True(tool.ProtocolTool.Annotations is { ReadOnlyHint: true, OpenWorldHint: false }, tool.Name));
            Assert.Contains("uitest_record_start", agent.ServerInstructions);
        }
        await using var control = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)]);
        var trusted = await control.ConnectAsync();
        var all = await trusted.ListToolsAsync();
        Assert.Equal(["uitest_generate", "uitest_record_start", "uitest_record_stop", "uitest_steps"], all.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        Assert.All(all.Where(tool => tool.Name.StartsWith("uitest_record", StringComparison.Ordinal)), tool => Assert.False(tool.ProtocolTool.Annotations!.ReadOnlyHint));
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task StartingWithNoAppRunningSaysHowToStartOne()
    {
        var host = new FakeHost(_root) { AppRunning = false };
        await using var server = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)]);
        var agent = await server.ConnectAsync();

        string error = await agent.FailAsync("uitest_record_start");
        Assert.Contains("Run with inspection", error, StringComparison.Ordinal);
        Assert.False(host.Recording);

        var empty = await agent.CallAsync("uitest_steps");
        Assert.Equal(0, empty.GetProperty("total").GetInt32());
        Assert.Contains("Nothing has been recorded", empty.Str("note"), StringComparison.Ordinal);
        Assert.Contains("Nothing has been recorded", await agent.FailAsync("uitest_generate"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordsListsStepsInPagesAndNeverShowsAPassword()
    {
        var host = new FakeHost(_root);
        await using var server = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)]);
        var agent = await server.ConnectAsync();
        Assert.Equal("Recording.", (await agent.CallAsync("uitest_record_start")).Str("message"));
        // Built from harmless parts so the test holds nothing that looks like a password.
        string typed = string.Concat("never", "-", "shown");
        host.Steps.Add(Step(1, UiTestRecordKinds.Type, "NameBox", "Ada"));
        host.Steps.Add(Step(2, UiTestRecordKinds.Secret, "PinBox", typed) with { Variable = "UITEST_PIN_BOX" });
        host.Steps.Add(Step(3, UiTestRecordKinds.Click, "Save", strength: UiTestRecordStrengths.Weak));
        for (int i = 4; i <= 600; i++) host.Steps.Add(Step(i, UiTestRecordKinds.Click, "Button" + i));

        var stopped = await agent.CallAsync("uitest_record_stop");
        Assert.False(stopped.GetProperty("recording").GetBoolean());
        Assert.Equal(600, stopped.GetProperty("total").GetInt32());
        Assert.Equal(1, stopped.GetProperty("weakSteps").GetInt32());
        Assert.True(stopped.GetProperty("capReached").GetBoolean());
        var rows = stopped.Items("items").ToArray();
        Assert.Equal(100, rows.Length);
        Assert.Equal(100, stopped.GetProperty("nextOffset").GetInt32());
        Assert.Equal("Type 'Ada' into 'NameBox'", rows[0].Str("description"));
        Assert.Equal("AutomationId NameBox", rows[0].Str("locator"));
        Assert.Equal("UITEST_PIN_BOX", rows[1].Str("variable"));
        Assert.False(rows[1].TryGetProperty("value", out _));
        Assert.Equal("weak", rows[2].Str("strength"));
        Assert.Contains("Visible text", rows[2].Str("note"), StringComparison.Ordinal);
        Assert.DoesNotContain(typed, stopped.GetRawText(), StringComparison.Ordinal);

        var page = await agent.CallAsync("uitest_steps", new { offset = 500, limit = 500 });
        Assert.Equal(100, page.Items("items").Count());
        Assert.Equal(501, page.Items("items").First().GetProperty("number").GetInt32());
        Assert.False(page.TryGetProperty("nextOffset", out _));
        Assert.Contains("between 1 and 500", await agent.FailAsync("uitest_steps", new { limit = 501 }), StringComparison.Ordinal);
        Assert.Contains("negative", await agent.FailAsync("uitest_steps", new { offset = -1 }), StringComparison.Ordinal);
        Assert.Equal(["start", "stop"], host.Calls);

        Assert.Equal("Recording.", (await agent.CallAsync("uitest_record_start", new { clear = true })).Str("message"));
        Assert.Equal(0, (await agent.CallAsync("uitest_steps")).GetProperty("total").GetInt32());
        Assert.Equal(["start", "stop", "start, clearing"], host.Calls);
    }

    [Fact]
    public async Task GeneratesCodeWithoutWritingAFileAndCutsItToTheBudget()
    {
        var host = new FakeHost(_root);
        for (int i = 1; i <= 200; i++) host.Steps.Add(Step(i, UiTestRecordKinds.Type, "Field" + i, new string('x', 40)));
        await using var server = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)], allowControl: false);
        var agent = await server.ConnectAsync();
        var before = Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories);

        var code = await agent.CallAsync("uitest_generate", new { className = "CheckoutTests", methodName = "FillsTheForm" });
        Assert.Equal("CheckoutTests.cs", code.Str("fileName"));
        Assert.Equal("NUnit", code.Str("framework"));
        Assert.Equal("flaui", code.Str("driver"));
        Assert.Contains("public class CheckoutTests", code.Str("code"), StringComparison.Ordinal);
        Assert.Contains("[Test]", code.Str("code"), StringComparison.Ordinal);
        Assert.Contains(code.Items("notes"), note => note.GetString()!.Contains("does not reference FlaUI.UIA3", StringComparison.Ordinal));
        Assert.Equal(200, code.GetProperty("stepsIncluded").GetInt32());
        Assert.False(code.GetProperty("truncated").GetBoolean());

        var cut = await agent.CallAsync("uitest_generate", new { className = "CheckoutTests", methodName = "FillsTheForm", driver = "uiautomation", framework = "xunit", maxCharacters = 9000 });
        Assert.True(cut.GetProperty("truncated").GetBoolean());
        Assert.True(cut.Str("code").Length <= 9000);
        Assert.InRange(cut.GetProperty("stepsIncluded").GetInt32(), 1, 199);
        Assert.Contains("[Fact]", cut.Str("code"), StringComparison.Ordinal);
        Assert.Contains("System.Windows.Automation", cut.Str("code"), StringComparison.Ordinal);
        Assert.Contains(cut.Items("notes"), note => note.GetString()!.Contains("were left out", StringComparison.Ordinal));

        Assert.Equal(before, Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task RefusesNamesAndChoicesItCannotUse()
    {
        var host = new FakeHost(_root);
        host.Steps.Add(Step(1, UiTestRecordKinds.Click, "Save"));
        await using var server = await McpTestServer.StartAsync([new UiTestRecordToolProvider(host)], allowControl: false);
        var agent = await server.ConnectAsync();

        Assert.Contains("keyword", await agent.FailAsync("uitest_generate", new { className = "class" }), StringComparison.Ordinal);
        Assert.Contains("same name", await agent.FailAsync("uitest_generate", new { className = "Same", methodName = "Same" }), StringComparison.Ordinal);
        Assert.Contains("longer than", await agent.FailAsync("uitest_generate", new { className = new string('a', 10_000) }), StringComparison.Ordinal);
        Assert.Contains("not a driver", await agent.FailAsync("uitest_generate", new { driver = "selenium" }), StringComparison.Ordinal);
        Assert.Contains("not a test framework", await agent.FailAsync("uitest_generate", new { framework = "mocha" }), StringComparison.Ordinal);
        Assert.Contains("between 1,000", await agent.FailAsync("uitest_generate", new { maxCharacters = 10 }), StringComparison.Ordinal);
        Assert.Contains("at least", await agent.FailAsync("uitest_generate", new { maxCharacters = 1000 }), StringComparison.Ordinal);
        Assert.Contains("No test project is named Missing", await agent.FailAsync("uitest_generate", new { testProject = "Missing" }), StringComparison.Ordinal);
    }
}
