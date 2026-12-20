using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>Who may reach the server, and what it tells a client about itself.</summary>
public sealed class McpServerTests
{
    private static readonly string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"raw","version":"1"}}}""";

    private static HttpRequestMessage Post(Uri endpoint, string? token, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Fact]
    public async Task OnlyALocalCallerWithTheTokenGetsIn()
    {
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(new StubProfiler())]);
        using var http = new HttpClient();
        var endpoint = test.Server.Endpoint;

        var anonymous = await http.SendAsync(Post(endpoint, null, Initialize));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("Bearer", Assert.Single(anonymous.Headers.WwwAuthenticate).Scheme);
        Assert.Contains("Authorization: Bearer", await anonymous.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Post(endpoint, McpTestServer.Token + "x", Initialize))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Post(endpoint, McpTestServer.Token[..^1], Initialize))).StatusCode);
        var basic = Post(endpoint, null, Initialize);
        basic.Headers.Authorization = new("Basic", McpTestServer.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(basic)).StatusCode);
        // The token does not open anything but the endpoint.
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(Post(new Uri(endpoint, "/"), McpTestServer.Token, Initialize))).StatusCode);

        // A web page that reaches 127.0.0.1 through a name of its own (DNS rebinding) carries that name, and an Origin.
        var rebound = Post(endpoint, McpTestServer.Token, Initialize);
        rebound.Headers.Host = "attacker.example:" + endpoint.Port;
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(rebound)).StatusCode);
        var page = Post(endpoint, McpTestServer.Token, Initialize);
        page.Headers.Add("Origin", "https://attacker.example");
        var refused = await http.SendAsync(page);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(refused.Headers.Contains("Access-Control-Allow-Origin"));
        var preflight = new HttpRequestMessage(HttpMethod.Options, endpoint);
        preflight.Headers.Add("Origin", "https://attacker.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        var answered = await http.SendAsync(preflight);
        Assert.False(answered.IsSuccessStatusCode);
        Assert.False(answered.Headers.Contains("Access-Control-Allow-Origin"));

        // A local tool that names this machine is served, by either spelling.
        foreach (string origin in new[] { "http://localhost:3000", "http://127.0.0.1:" + endpoint.Port })
        {
            var local = Post(new Uri($"http://localhost:{endpoint.Port}/mcp"), McpTestServer.Token, Initialize);
            local.Headers.Add("Origin", origin);
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(local)).StatusCode);
        }
    }

    [Fact]
    public async Task ItListensOnTheLoopbackInterfaceOnly()
    {
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(new StubProfiler())]);
        var addresses = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).ToArray();
        foreach (var address in addresses)
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            var error = await Record.ExceptionAsync(() => socket.ConnectAsync(address, test.Server.Endpoint.Port).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(error is SocketException or TimeoutException, $"The server answered on {address}.");
        }
        using var loopback = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await loopback.ConnectAsync(IPAddress.Loopback, test.Server.Endpoint.Port);
        Assert.Equal("127.0.0.1", test.Server.Endpoint.Host);
    }

    [Fact]
    public async Task StartingRefusesAWeakTokenABadPortAndATakenPort()
    {
        var provider = new TracingToolProvider(new StubProfiler());
        await using var test = await McpTestServer.StartAsync([provider]);
        var taken = await Assert.ThrowsAsync<InvalidOperationException>(() => StudioMcpServer.StartAsync(test.Server.Options, [provider]));
        Assert.Contains($"Port {test.Server.Endpoint.Port} is in use", taken.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => StudioMcpServer.StartAsync(test.Server.Options with { Port = McpTestServer.FreePort(), Token = "short" }, [provider]));
        await Assert.ThrowsAsync<ArgumentException>(() => StudioMcpServer.StartAsync(test.Server.Options with { Port = 80 }, [provider]));
        Assert.Contains("Two tools are named 'trace_list_processes'", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StudioMcpServer.StartAsync(test.Server.Options with { Port = McpTestServer.FreePort() }, [provider, provider]))).Message);
        // Tokens are long, different every time, and safe to paste into a shell or a JSON file.
        string token = StudioMcpOptions.NewToken();
        Assert.Equal(43, token.Length);
        Assert.NotEqual(token, StudioMcpOptions.NewToken());
        Assert.Matches("^[A-Za-z0-9_-]+$", token);
    }

    [Fact]
    public async Task AClientLearnsWhatTheServerIsAndHowToUseIt()
    {
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(new StubProfiler()), new StudioToolProvider(new StubHost()), new MemoryToolProvider(new StubMemory())]);
        var client = await test.ConnectAsync();
        Assert.Equal(("wpfstudio", "WpfStudio", "1.2.3"), (client.ServerInfo!.Name, client.ServerInfo.Title, client.ServerInfo.Version));
        string instructions = client.ServerInstructions ?? "";
        Assert.Contains("## Performance profiler", instructions);
        Assert.Contains("## Workspace and editor", instructions);
        Assert.Contains("## Memory profiler", instructions);
        Assert.Contains("Results are bounded", instructions);

        var tools = (await client.ListToolsAsync()).Select(t => t.ProtocolTool).ToArray();
        Assert.Equal(test.Server.ToolNames, tools.Select(t => t.Name));
        Assert.Equal(
            ["trace_list_processes", "trace_start", "trace_list", "trace_status", "trace_stop", "trace_discard", "trace_open", "trace_close", "trace_summary", "trace_call_tree", "trace_hot_spots",
                "trace_method", "trace_timeline", "trace_events", "trace_event_groups", "trace_event", "trace_compare", "trace_export",
                "studio_get_workspace", "studio_find_symbol", "studio_open_file", "studio_show_trace",
                "memory_list_processes", "memory_capture", "memory_types", "memory_objects", "memory_object", "memory_close"],
            tools.Select(t => t.Name));
        foreach (var tool in tools)
        {
            // Everything a model chooses a tool by: a name in one style, a title, a description that says when to use it, and hints.
            Assert.Matches("^(trace|studio|memory)_[a-z_]+$", tool.Name);
            Assert.False(string.IsNullOrWhiteSpace(tool.Title), tool.Name);
            Assert.True(tool.Description is { Length: >= 60 }, tool.Name);
            var hints = tool.Annotations ?? throw new Xunit.Sdk.XunitException(tool.Name + " has no annotations.");
            Assert.NotNull(hints.ReadOnlyHint);
            Assert.Equal(false, hints.OpenWorldHint);
            if (hints.ReadOnlyHint == false) Assert.NotNull(hints.DestructiveHint);
            Assert.NotNull(tool.OutputSchema);
            Assert.Equal("object", tool.InputSchema.GetProperty("type").GetString());
            if (!tool.InputSchema.TryGetProperty("properties", out var properties)) continue;
            foreach (var property in properties.EnumerateObject())
            {
                Assert.True(property.Value.TryGetProperty("description", out var description) && description.GetString()!.Length > 10, $"{tool.Name}.{property.Name} has no description.");
                Assert.NotEqual("cancellationToken", property.Name);
                Assert.NotEqual("progress", property.Name);
            }
        }
        // Only what deletes is marked destructive, and only what reads is marked read-only.
        Assert.Equal(["trace_discard"], tools.Where(t => t.Annotations!.DestructiveHint == true).Select(t => t.Name));
        Assert.Equal(
            ["trace_start", "trace_stop", "trace_discard", "trace_open", "trace_close", "trace_export", "studio_open_file", "studio_show_trace", "memory_capture", "memory_close"],
            tools.Where(t => t.Annotations!.ReadOnlyHint == false).Select(t => t.Name));

        // Choices are spelled out in the schema, so a model does not have to guess the words.
        var tree = tools.Single(t => t.Name == "trace_call_tree").InputSchema;
        Assert.Equal(["sessionId"], tree.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["time", "allocations", "contention", "exceptions"], Enum(tree, "metric"));
        Assert.Equal(["cpu", "active", "blocked", "wall"], Enum(tree, "time"));
        Assert.Equal("active", tree.GetProperty("properties").GetProperty("time").GetProperty("default").GetString());
        Assert.Contains("garbage_collection", Enum(tools.Single(t => t.Name == "trace_events").InputSchema, "kind"));
        Assert.Contains("flame_graph", Enum(tools.Single(t => t.Name == "studio_show_trace").InputSchema, "view"));
    }

    private static string[] Enum(JsonElement schema, string property)
    {
        var definition = schema.GetProperty("properties").GetProperty(property);
        if (!definition.TryGetProperty("enum", out var values))
            values = definition.GetProperty("anyOf").EnumerateArray().First(a => a.TryGetProperty("enum", out _)).GetProperty("enum");
        return [.. values.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)];
    }

    [Fact]
    public async Task ClientsOfEarlierProtocolRevisionsAreServedWithoutASession()
    {
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(new StubProfiler())]);
        using var http = new HttpClient();
        var response = await http.SendAsync(Post(test.Server.Endpoint, McpTestServer.Token, Initialize));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Mcp-Session-Id"));
        Assert.False(response.Headers.Contains("Server"));
        string body = await response.Content.ReadAsStringAsync();
        string json = body.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal))?[5..] ?? body;
        var result = JsonDocument.Parse(json).RootElement.GetProperty("result");
        Assert.Equal("2025-03-26", result.Str("protocolVersion"));
        Assert.Equal("wpfstudio", result.GetProperty("serverInfo").Str("name"));
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));

        // Each request stands alone: a tool call needs no handshake before it.
        var call = await http.SendAsync(Post(test.Server.Endpoint, McpTestServer.Token, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"trace_list","arguments":{}}}"""));
        Assert.Equal(HttpStatusCode.OK, call.StatusCode);
        Assert.Contains("Nothing is being recorded", await call.Content.ReadAsStringAsync());
        // There is no session to open a stream on or to end.
        Assert.False((await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, test.Server.Endpoint) { Headers = { Authorization = new("Bearer", McpTestServer.Token), Accept = { new("text/event-stream") } } })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task WhatTheUserDidNotAllowIsNotOffered()
    {
        IMcpToolProvider[] providers = [new TracingToolProvider(new StubProfiler()), new StudioToolProvider(new StubHost()), new MemoryToolProvider(new StubMemory())];
        await using (var readOnly = await McpTestServer.StartAsync(providers, allowControl: false, allowLaunch: true))
        {
            var client = await readOnly.ConnectAsync();
            var tools = await client.ListToolsAsync();
            Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint, t.Name));
            Assert.Contains(tools, t => t.Name == "trace_call_tree");
            Assert.DoesNotContain(tools, t => t.Name is "trace_start" or "studio_open_file" or "memory_capture");
            // Not listing a tool is not what keeps it from running: it is not there.
            var error = await Record.ExceptionAsync(async () => await client.CallToolAsync("trace_start", new Dictionary<string, object?> { ["processId"] = 1 }));
            Assert.IsType<ModelContextProtocol.McpProtocolException>(error);
        }
        await using var attachOnly = await McpTestServer.StartAsync(providers);
        var agent = await attachOnly.ConnectAsync();
        Assert.Contains(await agent.ListToolsAsync(), t => t.Name == "trace_start");
        string refused = await agent.FailAsync("trace_start", new { program = typeof(McpServerTests).Assembly.Location });
        Assert.Contains("Starting programs is turned off", refused);
        Assert.Contains("Settings > Agents > Start programs", refused);
        Assert.Contains("processId", refused);
    }

    [Fact]
    public void SetupSnippetsCarryTheAddressAndTheToken()
    {
        var endpoint = new StudioMcpOptions { Token = McpTestServer.Token, TraceDirectory = "." }.Endpoint;
        Assert.Equal("http://127.0.0.1:47631/mcp", endpoint.ToString());
        Assert.Equal($"claude mcp add --transport http wpfstudio http://127.0.0.1:47631/mcp --header \"Authorization: Bearer {McpTestServer.Token}\"", McpClientSetup.ClaudeCode(endpoint, McpTestServer.Token));
        var server = JsonDocument.Parse(McpClientSetup.McpServersJson(endpoint, McpTestServer.Token)).RootElement.GetProperty("mcpServers").GetProperty("wpfstudio");
        Assert.Equal(("http", "http://127.0.0.1:47631/mcp", "Bearer " + McpTestServer.Token), (server.Str("type"), server.Str("url"), server.GetProperty("headers").Str("Authorization")));
        Assert.Equal("http://127.0.0.1:47631/mcp", JsonDocument.Parse(McpClientSetup.VsCodeJson(endpoint, McpTestServer.Token)).RootElement.GetProperty("servers").GetProperty("wpfstudio").Str("url"));
        // Cursor's entry is the address and the headers and nothing else: that is the whole of what its documentation shows.
        var cursor = JsonDocument.Parse(McpClientSetup.CursorJson(endpoint, McpTestServer.Token)).RootElement.GetProperty("mcpServers").GetProperty("wpfstudio");
        Assert.Equal(["url", "headers"], cursor.EnumerateObject().Select(property => property.Name));
        Assert.Equal(("http://127.0.0.1:47631/mcp", "Bearer " + McpTestServer.Token), (cursor.Str("url"), cursor.GetProperty("headers").Str("Authorization")));
    }

    [Fact]
    public void SetupSnippetsAreWrittenAsAPersonReadsThem()
    {
        var endpoint = new StudioMcpOptions { Token = McpTestServer.Token, TraceDirectory = "." }.Endpoint;
        // The settings page shows the snippet with the token masked by bullets. Written as \u2022 they read as a broken header.
        string masked = new('\u2022', 12);
        foreach (string text in (string[])[McpClientSetup.McpServersJson(endpoint, masked), McpClientSetup.CursorJson(endpoint, masked), McpClientSetup.VsCodeJson(endpoint, masked), McpClientSetup.ClaudeCode(endpoint, masked)])
        {
            Assert.Contains("Bearer " + masked, text);
            Assert.DoesNotContain("\\u", text);
        }
        // Characters a token or an address may hold stay as they are, and the text is still the JSON a client parses.
        string awkward = "a+b/c=d&e<f>'g";
        string json = McpClientSetup.CursorJson(endpoint, awkward);
        Assert.Contains("Bearer " + awkward, json);
        Assert.Equal("Bearer " + awkward, JsonDocument.Parse(json).RootElement.GetProperty("mcpServers").GetProperty("wpfstudio").GetProperty("headers").Str("Authorization"));
        Assert.Equal("Bearer quote\"and\\slash", JsonDocument.Parse(McpClientSetup.VsCodeJson(endpoint, "quote\"and\\slash")).RootElement.GetProperty("servers").GetProperty("wpfstudio").GetProperty("headers").Str("Authorization"));
    }
}

/// <summary>A profiler with nothing in it, for the tests that are about the server and not about traces.</summary>
internal sealed class StubProfiler : ITraceProfiler
{
    private static InvalidOperationException None(string id) => new($"There is no open trace '{id}'. It was closed, or the profiler restarted.");
    public Task<IReadOnlyList<ProfileProcess>> GetTraceableProcessesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProfileProcess>>([]);
    public Task<TraceRecordingStatus> StartRecordingAsync(TraceRecordingRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException($"Process {request.ProcessId} is not running.");
    public Task<TraceRecordingStatus> GetRecordingStatusAsync(string recordingId, CancellationToken cancellationToken = default) => throw None(recordingId);
    public Task<TraceSummary> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default) => throw None(recordingId);
    public Task CancelRecordingAsync(string recordingId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<IReadOnlyList<TraceRecordingStatus>> GetRecordingsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TraceRecordingStatus>>([]);
    public Task<IReadOnlyList<TraceSessionInfo>> GetOpenTracesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TraceSessionInfo>>([]);
    public Task<TraceSummary> OpenTraceAsync(string path, CancellationToken cancellationToken = default) => throw new FileNotFoundException("There is no trace at " + path);
    public Task<TraceSummary> GetSummaryAsync(string sessionId, CancellationToken cancellationToken = default) => throw None(sessionId);
    public Task CloseTraceAsync(string sessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<TraceCallTree> GetCallTreeAsync(TraceCallTreeRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceHotSpots> GetHotSpotsAsync(TraceHotSpotRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceMethodDetails> GetMethodAsync(TraceMethodRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceFlameGraph> GetFlameGraphAsync(TraceFlameRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceTimeline> GetTimelineAsync(TraceTimelineRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceEventPage> GetEventsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) => throw None(query.SessionId);
    public Task<TraceEventGroups> GetEventGroupsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) => throw None(query.SessionId);
    public Task<TraceEventDetails> GetEventAsync(TraceEventRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<TraceComparison> CompareAsync(TraceCompareRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
    public Task<string> ExportAsync(TraceExportRequest request, CancellationToken cancellationToken = default) => throw None(request.SessionId);
}

internal sealed class StubHost : IStudioHost
{
    public List<string> Calls { get; } = [];
    public StudioWorkspace Workspace { get; set; } = new("1.2.3", null, [], "traces", "Nothing is open.");
    public Task<StudioWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken) => Task.FromResult(Workspace);

    public Task<IReadOnlyList<StudioSymbol>> FindSymbolsAsync(string query, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StudioSymbol>>(query == "Checkout" ? [new("Checkout", "Method", "Shop.Orders", "/src/Orders.cs", 42)] : []);

    public Task OpenFileAsync(string path, int? line, CancellationToken cancellationToken)
    {
        Calls.Add($"open {Path.GetFileName(path)}:{line}");
        return Task.CompletedTask;
    }

    public Task ShowTraceAsync(StudioTraceFocus focus, CancellationToken cancellationToken)
    {
        if (focus.SessionId == "closed") throw new InvalidOperationException("That trace is not open in the profiler.");
        Calls.Add($"show {focus.SessionId} {focus.View} {focus.Method} {focus.StartMs}-{focus.EndMs}");
        return Task.CompletedTask;
    }
}

internal sealed class StubMemory : IMemoryProfiler
{
    public Task<IMemorySession> OpenAsync(HeapCaptureRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No process.");
    public Task<IReadOnlyList<ProfileProcess>> GetProcessesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProfileProcess>>([]);
}
