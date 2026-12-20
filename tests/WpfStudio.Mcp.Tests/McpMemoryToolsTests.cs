using WpfStudio.Contracts.Profiling;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The memory tools over a heap described by hand. What they are checked for is what they add: sessions, limits,
/// paging and the shape of their answers. Reading a real heap is the profiling suite's subject.
/// </summary>
public sealed class McpMemoryToolsTests
{
    [Fact]
    public async Task AnAgentSnapshotsAHeapAndFollowsALeakToWhatHoldsIt()
    {
        var memory = new FakeMemory();
        await using var provider = new MemoryToolProvider(memory);
        await using var test = await McpTestServer.StartAsync([provider]);
        var agent = await test.ConnectAsync();
        var process = (await agent.CallAsync("memory_list_processes")).Items("processes").Single();
        Assert.Equal((4242, "Shop", ".NET Framework", 256.0), (process.GetProperty("processId").GetInt32(), process.Str("name"), process.Str("runtime"), process.Num("workingSetMb")));

        var snapshot = await agent.CallAsync("memory_capture", new { processId = 4242 });
        string sessionId = snapshot.Str("sessionId");
        Assert.Equal(4242, memory.Requests.Single().ProcessId);
        Assert.Equal(7_000_000, memory.Requests.Single().ProcessStartTimeUtcTicks);
        Assert.Equal((3, 96.0, true), (snapshot.GetProperty("objects").GetInt32(), snapshot.Num("managedMb"), snapshot.GetProperty("complete").GetBoolean()));
        var insight = snapshot.Items("insights").Single();
        Assert.Equal(("event-leak", "High"), (insight.Str("id"), insight.Str("severity")));
        Assert.Equal("t-page", insight.Items("evidence").Single().Str("typeKey"));
        // Ranked by what the instances keep alive, not by their own size.
        Assert.Equal(["Shop.OrderPage", "System.Byte[]"], snapshot.Items("topTypes").Select(t => t.Str("type")));
        Assert.Equal(64.0, snapshot.Items("topTypes").First().Num("retainedMb"));

        var bySize = await agent.CallAsync("memory_types", new { sessionId, orderBy = "shallow", limit = 1 });
        Assert.Equal((2, "System.Byte[]"), (bySize.GetProperty("typeCount").GetInt32(), bySize.Items("types").Single().Str("type")));
        Assert.Equal("Shop.OrderPage", (await agent.CallAsync("memory_types", new { sessionId, search = "shop" })).Items("types").Single().Str("type"));

        var objects = await agent.CallAsync("memory_objects", new { sessionId, typeKey = "t-page", limit = 1 });
        Assert.Equal((2, 1), (objects.GetProperty("total").GetInt32(), objects.GetProperty("nextOffset").GetInt32()));
        var rest = await agent.CallAsync("memory_objects", new { sessionId, typeKey = "t-page", limit = 1, offset = 1 });
        Assert.False(rest.TryGetProperty("nextOffset", out _));
        int page = objects.Items("objects").Single().GetProperty("objectId").GetInt32();

        var details = await agent.CallAsync("memory_object", new { sessionId, objectId = page });
        Assert.Equal("OrderPage { Title = \"Orders\" }", details.Str("preview"));
        Assert.Contains(details.Items("fields"), f => f.Str("name") == "_rows" && f.GetProperty("objectId").GetInt32() == 3);
        // The chain that keeps it alive reads from the root down to the object.
        Assert.Equal(
            ["[Static root] Shop.EventBus.Instance -> Shop.EventBus", "Shop.EventBus._handlers -> System.EventHandler", "System.EventHandler._target -> Shop.OrderPage"],
            details.Items("rootPaths").Single().EnumerateArray().Select(s => s.GetString()));
        Assert.False(details.GetProperty("truncated").GetBoolean());

        Assert.Contains("exactly one of processId", await agent.FailAsync("memory_capture"));
        Assert.Contains("not a running .NET process", await agent.FailAsync("memory_capture", new { processId = 1 }));
        Assert.Contains("There is no file at", await agent.FailAsync("memory_capture", new { dumpPath = Path.Combine(test.Directory, "missing.dmp") }));

        // Three snapshots at most, each a heap held in a worker; closing one makes room and ends its worker.
        await agent.CallAsync("memory_capture", new { dumpPath = typeof(McpMemoryToolsTests).Assembly.Location });
        await agent.CallAsync("memory_capture", new { processId = 4242 });
        string full = await agent.FailAsync("memory_capture", new { processId = 4242 });
        Assert.Contains("3 snapshots are open already", full);
        Assert.Contains(sessionId, full);
        await agent.CallAsync("memory_close", new { sessionId });
        Assert.Equal(1, memory.Sessions[0].Disposed);
        await agent.CallAsync("memory_close", new { sessionId });
        Assert.Contains("memory_capture", await agent.FailAsync("memory_types", new { sessionId }));
        await agent.CallAsync("memory_capture", new { processId = 4242 });

        // Stopping the provider ends every snapshot an agent left open.
        await provider.DisposeAsync();
        Assert.All(memory.Sessions, s => Assert.Equal(1, s.Disposed));
    }

    [Fact]
    public async Task CapturesTakenAtTheSameTimeShareTheLimit()
    {
        var memory = new FakeMemory { Reading = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var provider = new MemoryToolProvider(memory);
        await using var test = await McpTestServer.StartAsync([provider]);
        var agent = await test.ConnectAsync();
        // Three heaps are being read and no snapshot is open yet, which is when a fourth used to find room.
        var captures = Enumerable.Range(0, 3).Select(_ => agent.CallAsync("memory_capture", new { processId = 4242 })).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (memory.RequestCount < 3)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), "The three captures did not all reach the profiler.");
            await Task.Delay(20);
        }
        Assert.Contains("3 snapshots are being captured already", await agent.FailAsync("memory_capture", new { processId = 4242 }));
        Assert.Equal(3, memory.RequestCount);

        memory.Reading.SetResult();
        var sessions = (await Task.WhenAll(captures)).Select(snapshot => snapshot.Str("sessionId")).ToArray();
        Assert.Equal(3, sessions.Distinct().Count());
        Assert.Contains("3 snapshots are open already", await agent.FailAsync("memory_capture", new { processId = 4242 }));
        // A place is given back when its snapshot is closed, as before.
        await agent.CallAsync("memory_close", new { sessionId = sessions[0] });
        await agent.CallAsync("memory_capture", new { processId = 4242 });
    }

    private sealed class FakeMemory : IMemoryProfiler
    {
        private readonly object _gate = new();
        public List<HeapCaptureRequest> Requests { get; } = [];
        public List<FakeSession> Sessions { get; } = [];
        /// <summary>When set, a capture stays in progress until this completes.</summary>
        public TaskCompletionSource? Reading { get; init; }

        public int RequestCount
        {
            get
            {
                lock (_gate) return Requests.Count;
            }
        }

        public Task<IReadOnlyList<ProfileProcess>> GetProcessesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProfileProcess>>([new(4242, "Shop", 7_000_000, 256 * 1048576L, ".NET Framework")]);

        public async Task<IMemorySession> OpenAsync(HeapCaptureRequest request, CancellationToken cancellationToken = default)
        {
            FakeSession session = new();
            lock (_gate)
            {
                Requests.Add(request);
                Sessions.Add(session);
            }
            if (Reading is not null) await Reading.Task.WaitAsync(cancellationToken);
            return session;
        }
    }

    private sealed class FakeSession : IMemorySession
    {
        private const long Mb = 1048576;
        private static readonly MemoryObjectInfo Page1 = new(1, "0x1000", "t-page", "Shop.OrderPage", "Shop", 96, 40 * Mb, true, "Gen2", false);
        private static readonly MemoryObjectInfo Page2 = new(2, "0x2000", "t-page", "Shop.OrderPage", "Shop", 96, 24 * Mb, true, "Gen2", false);
        public int Disposed { get; private set; }

        public HeapSummary Summary { get; } = new("Shop (4242)", ".NET Framework 4.8", "X64", DateTimeOffset.UnixEpoch, 3, 96 * Mb, 90 * Mb, 6 * Mb, 0, 5, 2, true, [],
            [new("t-bytes", "System.Byte[]", "mscorlib", 1, 60 * Mb, 1, 60 * Mb, 60 * Mb), new("t-page", "Shop.OrderPage", "Shop", 2, 192, 2, 40 * Mb, 64 * Mb)],
            Insights: [new("event-leak", "Leak", "High", "Pages are kept alive by an event", "2 OrderPage instances are reachable only through EventBus handlers.", "Unsubscribe when the page closes.", 2, 64 * Mb,
                [new("Shop.OrderPage", "held by EventBus._handlers", 2, 64 * Mb, "t-page")])],
            TopRetainers: [Page1]);

        public Task<MemoryObjectPage> GetObjectsAsync(MemoryObjectQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MemoryObjectPage(2, [.. new[] { Page1, Page2 }.Skip(query.Skip).Take(query.Take)]));

        public Task<MemoryObjectDetails> InspectAsync(int objectId, CancellationToken cancellationToken = default) => Task.FromResult(new MemoryObjectDetails(Page1, "OrderPage { Title = \"Orders\" }",
            [new("Title", "System.String", "\"Orders\""), new("_rows", "System.Byte[]", "byte[62914560]", 3)], [], [],
            [new([new(1, null, 10, "Shop.EventBus", "Shop.EventBus", "Instance", "Static", true, false), new(2, 10, 11, "Shop.EventBus", "System.EventHandler", "_handlers", "Field", false, false),
                new(3, 11, 1, "System.EventHandler", "Shop.OrderPage", "_target", "Field", false, false)])],
            [], ["Reachable only through an event handler."], 1, 1, false, false));

        public Task<MemoryGraph> GetGraphAsync(MemoryGraphRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryGraph> GetNeighborsAsync(MemoryNeighborRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryReleaseEstimate> EstimateReleaseAsync(MemoryReleaseRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryDominatorPage> GetDominatorsAsync(MemoryDominatorQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryRetainedComposition> GetRetainedAsync(int objectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryRetentionFlow> GetRetentionFlowAsync(MemoryFlowRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryObjectChildren> GetChildrenAsync(MemoryChildrenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryInstanceGroups> GetInstanceGroupsAsync(MemoryGroupRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemorySunburst> GetDominatorTreeAsync(MemoryDominatorTreeRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask DisposeAsync()
        {
            Disposed++;
            return ValueTask.CompletedTask;
        }
    }
}
