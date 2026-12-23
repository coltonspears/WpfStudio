using ModelContextProtocol.Protocol;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The tools that let an agent see a WPF view, as an agent meets them: a real server over HTTP, the fake IDE's solution
/// on disk, and a preview and Live XAML that answer with what each test put in.
/// </summary>
public sealed class McpWpfToolsTests
{
    // A real 2 by 1 PNG: the signature, then whatever; the tools pass the bytes through without decoding them.
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];

    [Fact]
    public async Task TheToolsOnlyReadAndAreOfferedAtTheReadLevel()
    {
        using var ide = new FakeIde();
        var wpf = new FakeWpf();
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)], allowControl: false);
        var agent = await server.ConnectAsync();
        var tools = (await agent.ListToolsAsync()).ToDictionary(t => t.Name);
        Assert.Equal(["live_binding_failures", "live_property", "live_visual_tree", "xaml_diagnostics", "xaml_preview_render"], tools.Keys.Order(StringComparer.Ordinal));
        Assert.All(tools.Values, t => Assert.True(t.ProtocolTool.Annotations is { ReadOnlyHint: true, OpenWorldHint: false }, t.Name));
        // The render tool returns a result of its own making, and still tells clients the shape of its structured part.
        var schema = tools["xaml_preview_render"].ProtocolTool.OutputSchema!.Value;
        Assert.True(schema.GetProperty("properties").TryGetProperty("imageAttached", out _));
        Assert.Contains("Live XAML", agent.ServerInstructions);
    }

    [Fact]
    public async Task ARenderAttachesThePngAndSaysWhatWasRendered()
    {
        using var ide = new FakeIde();
        var wpf = new FakeWpf();
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();
        wpf.Render = call => new(Snapshot(true, Png, 2, 1, [new("Brush 'Accent' was not found.", "Warning", 7, 12, Property: "Background"), new("A first error", "Error", 9)]),
            true, true, "Source preview · built assembly", ["Empty cart", "Full cart"]);

        var result = await agent.CallToolAsync("xaml_preview_render", new Dictionary<string, object?> { ["path"] = "src/Shop/CartView.xaml" });
        Assert.NotEqual(true, result.IsError);
        var image = Assert.Single(result.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(Png, image.DecodedData.ToArray());
        // The same structured result as every tool, checked against the schema the tool advertises.
        var json = await agent.CallAsync("xaml_preview_render", new { path = "src/Shop/CartView.xaml" });
        Assert.True(json.GetProperty("rendered").GetBoolean());
        Assert.True(json.GetProperty("imageAttached").GetBoolean());
        Assert.Equal(("editor", "source", 2.0, 1.0), (json.Str("source"), json.Str("mode"), json.Num("pixelWidth"), json.Num("pixelHeight")));
        Assert.True(json.GetProperty("unsavedEdits").GetBoolean());
        Assert.Equal(["error", "warning"], json.Items("diagnostics").Select(d => d.Str("severity")));
        Assert.Equal("Background", json.Items("diagnostics").Last().Str("property"));
        Assert.Equal(["Empty cart", "Full cart"], json.Items("scenarios").Select(s => s.GetString()));

        // Without a size the view sizes itself from its root; with one, the size is used as given.
        var first = wpf.Calls[0];
        Assert.Equal((ide.View, true, null, XamlPreviewMode.Source), (first.Path, first.SizeToRoot, first.Scenario, first.Mode));
        await agent.CallAsync("xaml_preview_render", new { path = ide.View, width = 400, height = 300, scenario = " Full cart ", mode = "compiled" });
        Assert.Equal((400.0, 300.0, false, "Full cart", XamlPreviewMode.Compiled), (wpf.Calls[^1].Width, wpf.Calls[^1].Height, wpf.Calls[^1].SizeToRoot, wpf.Calls[^1].Scenario, wpf.Calls[^1].Mode));
    }

    [Fact]
    public async Task ARenderShowsTheSituationAskedFor()
    {
        using var ide = new FakeIde();
        var wpf = new FakeWpf();
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();
        await agent.CallAsync("xaml_preview_render", new { path = ide.View });
        await agent.CallAsync("xaml_preview_render", new { path = ide.View, state = "longText", items = 30, seed = 4 });
        await agent.CallAsync("xaml_preview_render", new { path = ide.View, items = 0 });
        Assert.Equal([null, new(PreviewSampleState.LongText, 4, 30), new PreviewSampleSettings(ItemCount: 0)], wpf.Calls.Select(call => call.Sample));
        Assert.Contains("source mode", await agent.FailAsync("xaml_preview_render", new { path = ide.View, state = "empty", mode = "compiled" }), StringComparison.Ordinal);
        Assert.Contains("seed must be between", await agent.FailAsync("xaml_preview_render", new { path = ide.View, seed = -1 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARenderIsBoundedAndConfinedToTheSolutionsXaml()
    {
        using var ide = new FakeIde();
        var wpf = new FakeWpf();
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();

        Assert.Contains("between 32 and 2048", await agent.FailAsync("xaml_preview_render", new { path = ide.View, width = 10 }));
        Assert.Contains("between 32 and 2048", await agent.FailAsync("xaml_preview_render", new { path = ide.View, height = 5000 }));
        Assert.Contains("outside the folder", await agent.FailAsync("xaml_preview_render", new { path = Path.Combine(Path.GetTempPath(), "Elsewhere.xaml") }));
        Assert.Contains("outside the folder", await agent.FailAsync("xaml_preview_render", new { path = "../Other/View.xaml" }));
        Assert.Contains("not a XAML file", await agent.FailAsync("xaml_preview_render", new { path = "src/Shop/Cart.cs" }));
        Assert.Contains("There is no file", await agent.FailAsync("xaml_preview_render", new { path = "src/Shop/Missing.xaml" }));
        Assert.Empty(wpf.Calls);

        // An image larger than the bound is left out, and the result says how to get one.
        wpf.Render = _ => new(Snapshot(true, new byte[WpfTools.MaximumImageBytes + 1], 4000, 3000, []), false, false, "Source preview", []);
        var large = await agent.CallToolAsync("xaml_preview_render", new Dictionary<string, object?> { ["path"] = ide.View });
        Assert.Empty(large.Content.OfType<ImageContentBlock>());
        var json = await agent.CallAsync("xaml_preview_render", new { path = ide.View });
        Assert.False(json.GetProperty("imageAttached").GetBoolean());
        Assert.False(json.TryGetProperty("pixelWidth", out _));
        Assert.Contains("smaller width and height", json.Str("note"));

        // A view that does not render is an answer, not a failed call: its errors say what to fix.
        wpf.Render = _ => new(Snapshot(false, null, 0, 0, [new("Cannot create 'CartRow'.", "Error", 3, 5)], "XAML could not be loaded."), false, false, "Source preview", []);
        var failed = await agent.CallToolAsync("xaml_preview_render", new Dictionary<string, object?> { ["path"] = ide.View });
        Assert.NotEqual(true, failed.IsError);
        Assert.Empty(failed.Content.OfType<ImageContentBlock>());
        json = await agent.CallAsync("xaml_preview_render", new { path = ide.View });
        Assert.False(json.GetProperty("rendered").GetBoolean());
        Assert.Equal(1, json.GetProperty("errors").GetInt32());
        Assert.StartsWith("XAML could not be loaded. The view did not render.", json.Str("note"));

        // When the preview cannot run at all, the host's sentence reaches the model.
        wpf.Render = _ => throw new InvalidOperationException("The XAML preview could not start: the preview host is missing. Reinstall WpfStudio.");
        Assert.Contains("Reinstall WpfStudio", await agent.FailAsync("xaml_preview_render", new { path = ide.View }));
    }

    [Fact]
    public async Task XamlDiagnosticsAreTheXamlRowsOfTheSolutionOrOneFileAnalysedNow()
    {
        using var ide = new FakeIde();
        string other = ide.Write("src/Other/Main.xaml", "<Window />");
        ide.Problems = new([
            new(FakeIde.Problem("Warning", "XAMLBIND001", "'Totl' is not a property of CartViewModel.", ide.View, 4, 20), ProblemOrigin.Xaml),
            new(FakeIde.Problem("Info", "WSA001", "Button has no accessible name.", ide.View, 8, 6), ProblemOrigin.Xaml),
            new(FakeIde.Problem("Info", "XAML004", "Resource 'Accent' could not be resolved statically.", other, 2, 3), ProblemOrigin.Xaml),
            new(FakeIde.Problem("Error", "MC3072", "The property 'Foo' does not exist.", other, 5, 1), ProblemOrigin.Build),
            new(FakeIde.Problem("Error", "CS0103", "The name 'x' does not exist", ide.Cart, 4, 9), ProblemOrigin.Live),
        ], true, null, null);
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(new FakeWpf(), ide, ide)]);
        var agent = await server.ConnectAsync();

        var all = await agent.CallAsync("xaml_diagnostics");
        Assert.Equal(4, all.GetProperty("total").GetInt32());
        Assert.Equal(["MC3072", "XAMLBIND001", "XAML004", "WSA001"], all.Items("diagnostics").Select(d => d.Str("rule")));
        Assert.Equal(["syntax", "binding", "resource", "accessibility"], all.Items("diagnostics").Select(d => d.Str("category")));
        Assert.Equal(["binding", "resource", "accessibility", "syntax"], all.Items("categories").Select(c => c.Str("category")));
        Assert.True(all.GetProperty("analysisComplete").GetBoolean());

        var folder = await agent.CallAsync("xaml_diagnostics", new { path = "src/Shop", category = "accessibility" });
        Assert.Equal("WSA001", folder.Items("diagnostics").Single().Str("rule"));
        var page = await agent.CallAsync("xaml_diagnostics", new { limit = 1, offset = 1 });
        Assert.Equal(2, page.GetProperty("nextOffset").GetInt32());
        Assert.Equal("Nothing matches these filters.", (await agent.CallAsync("xaml_diagnostics", new { category = "unused" })).Str("note"));

        ide.FileDiagnostics = new([new("XAMLNS001", "The namespace alias 'd' is never used.", "Info", null, 1, 30, 0, 0, null, null)], true, false, null);
        var file = await agent.CallAsync("xaml_diagnostics", new { path = "src/Shop/CartView.xaml" });
        Assert.Contains("analyze " + ide.View, ide.Calls);
        Assert.Equal("editor", file.Str("source"));
        var row = file.Items("diagnostics").Single();
        Assert.Equal(("unused", ide.View, 1.0), (row.Str("category"), row.Str("path"), row.Num("line")));

        Assert.Contains("code_diagnostics", await agent.FailAsync("xaml_diagnostics", new { path = "src/Shop/Cart.cs" }));
        Assert.Contains("outside the folder", await agent.FailAsync("xaml_diagnostics", new { path = "../" }));

        ide.Problems = ide.Problems with { AnalysisComplete = false, Pending = "analysing XAML" };
        var pending = await agent.CallAsync("xaml_diagnostics");
        Assert.False(pending.GetProperty("analysisComplete").GetBoolean());
        Assert.Contains("analysing XAML", pending.Str("note"));
    }

    [Fact]
    public async Task WithoutARunningAppTheLiveToolsSaySoAndHowToStartOne()
    {
        using var ide = new FakeIde();
        var wpf = new FakeWpf();
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();
        foreach (var (tool, arguments) in new (string, object?)[] { ("live_visual_tree", null), ("live_property", new { nodeId = "n1" }), ("live_binding_failures", null) })
        {
            var result = await agent.CallAsync(tool, arguments);
            Assert.False(result.GetProperty("app").GetProperty("running").GetBoolean());
            Assert.Contains("No app is running under Live XAML", result.Str("note"));
            Assert.Contains("Run with XAML inspection", result.Str("note"));
        }
    }

    [Fact]
    public async Task TheLiveTreeIsBoundedAndDrilledIntoById()
    {
        using var ide = new FakeIde();
        // Window > Grid > (StackPanel > 30 Buttons, TextBlock). A ContentPresenter exists only in the visual tree.
        List<InspectionNode> nodes =
        [
            Node("w", null, "System.Windows.Window", "Main", window: "Shop"), Node("g", "w", "System.Windows.Controls.Grid", null),
            Node("s", "g", "System.Windows.Controls.StackPanel", "Rows"), Node("t", "g", "System.Windows.Controls.TextBlock", "Total"),
        ];
        nodes.AddRange(Enumerable.Range(1, 30).Select(i => Node("b" + i, "s", "System.Windows.Controls.Button", i == 7 ? "SaveButton" : null)));
        nodes.Add(Node("cp", "b1", "System.Windows.Controls.ContentPresenter", null, logicalParent: null));
        var wpf = new FakeWpf { Tree = new(App, nodes, false, null) };
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();

        var top = await agent.CallAsync("live_visual_tree", new { depth = 2 });
        Assert.Equal(["w", "g", "s", "t"], top.Items("nodes").Select(n => n.Str("id")));
        Assert.Equal([0, 1, 2, 2], top.Items("nodes").Select(n => n.GetProperty("depth").GetInt32()));
        Assert.Equal(("Window", "Main", "Shop", "0,0,100,20"), (top.Items("nodes").First().Str("type"), top.Items("nodes").First().Str("name"), top.Items("nodes").First().Str("window"), top.Items("nodes").First().Str("bounds")));
        Assert.Equal(30, top.Items("nodes").ElementAt(2).GetProperty("children").GetInt32());
        Assert.Contains("Pass one's id as root", top.Str("note"));
        Assert.Equal(35, top.GetProperty("total").GetInt32());
        Assert.Equal(1, wpf.Refreshes);

        var drilled = await agent.CallAsync("live_visual_tree", new { root = "s", depth = 1, maxNodes = 10 });
        Assert.Equal(10, drilled.Items("nodes").Count());
        Assert.True(drilled.GetProperty("truncated").GetBoolean());
        Assert.Equal("g", drilled.Items("nodes").First().Str("parentId"));

        var found = await agent.CallAsync("live_visual_tree", new { search = "save" });
        Assert.Equal("b7", found.Items("nodes").Single().Str("id"));
        Assert.DoesNotContain(found.Items("nodes"), n => n.Str("id") == "cp");
        Assert.Equal("cp", (await agent.CallAsync("live_visual_tree", new { search = "ContentPresenter" })).Items("nodes").Single().Str("id"));
        // The logical tree leaves out what only templates create.
        Assert.Empty((await agent.CallAsync("live_visual_tree", new { search = "ContentPresenter", logical = true })).Items("nodes"));

        Assert.Contains("Call live_visual_tree without root", await agent.FailAsync("live_visual_tree", new { root = "gone" }));
        Assert.Contains("between 1 and 64", await agent.FailAsync("live_visual_tree", new { depth = 0 }));
        Assert.Contains("between 1 and 1000", await agent.FailAsync("live_visual_tree", new { maxNodes = 5000 }));

        wpf.Tree = wpf.Tree with { App = App with { Paused = true }, Truncated = true };
        var paused = await agent.CallAsync("live_visual_tree", new { depth = 1 });
        Assert.True(paused.GetProperty("app").GetProperty("paused").GetBoolean());
        Assert.Contains("paused in the debugger", paused.Str("note"));
        Assert.Contains("at its limit", paused.Str("note"));
    }

    [Fact]
    public async Task LivePropertiesListWhatIsSetWithBindingsFirst()
    {
        using var ide = new FakeIde();
        var element = new InspectionElement(3, "b7", [
            Property("Width", "Double", "NaN", "Default"),
            Property("Margin", "Thickness", "4,2,4,2", "Local"),
            Property("Grid.Row", "Int32", "1", "Local", owner: "System.Windows.Controls.Grid"),
            Property("Content", "Object", "Save", "Local", binding: new("SaveText", "Active", "Healthy", "The binding works.", "CartViewModel")),
            Property("IsEnabled", "Boolean", "True", "Default", binding: new("CanSave", "PathError", "PathError", "CartViewModel has no property CanSave.", "CartViewModel")),
            Property("Tag", "Object", new string('x', 1000), "Local"),
        ], "Shop.CartViewModel", true);
        var wpf = new FakeWpf { Element = new(App, Node("b7", "s", "System.Windows.Controls.Button", "SaveButton"), element) };
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();

        var result = await agent.CallAsync("live_property", new { nodeId = "b7" });
        Assert.Equal(("Button", "SaveButton", "Shop.CartViewModel"), (result.Str("type"), result.Str("name"), result.Str("dataContextType")));
        Assert.Equal(["Content", "IsEnabled", "Grid.Row", "Margin", "Tag"], result.Items("properties").Select(p => p.Str("name")));
        var failing = result.Items("properties").ElementAt(1).GetProperty("binding");
        Assert.Equal(("CanSave", "PathError", "CartViewModel has no property CanSave."), (failing.Str("path"), failing.Str("status"), failing.Str("explanation")));
        Assert.False(result.Items("properties").First().GetProperty("binding").TryGetProperty("explanation", out _));
        Assert.Equal("System.Windows.Controls.Grid", result.Items("properties").ElementAt(2).Str("owner"));
        Assert.True(result.Items("properties").Last().Str("value").Length < 400);
        Assert.Equal(["b7"], wpf.Inspected);

        Assert.Equal(["Width"], (await agent.CallAsync("live_property", new { nodeId = "b7", name = "width", includeDefaults = true })).Items("properties").Select(p => p.Str("name")));
        var limited = await agent.CallAsync("live_property", new { nodeId = "b7", limit = 2 });
        Assert.True(limited.GetProperty("truncated").GetBoolean());
        Assert.Contains("3 more properties", limited.Str("note"));
        Assert.Contains("between 1 and 300", await agent.FailAsync("live_property", new { nodeId = "b7", limit = 0 }));

        wpf.Element = wpf.Element with { Element = element with { Available = false, Properties = [], Status = "This element has left the presentation tree." } };
        Assert.Contains("left the presentation tree. Call live_visual_tree", (await agent.CallAsync("live_property", new { nodeId = "b7" })).Str("note"));
        wpf.InspectFailure = "The app is paused in the debugger. Continue it, then call again.";
        Assert.Contains("paused in the debugger", await agent.FailAsync("live_property", new { nodeId = "b7" }));
    }

    [Fact]
    public async Task BindingFailuresListActiveOnesFirstWithTheirReason()
    {
        using var ide = new FakeIde();
        var now = DateTimeOffset.Now;
        var wpf = new FakeWpf
        {
            Bindings = new(App, [
                new("t", "TextBlock #Total", "Text", "Totl", "CartViewModel", "PathError", "CartViewModel has no property 'Totl'.", "NotObserved", 2, now.AddMinutes(-2)),
                new("b7", "Button #SaveButton", "IsEnabled", "CanSave", "CartViewModel", "PathError", "CartViewModel has no property 'CanSave'.", "Active", 5, now),
                new("b1", "Button", "Content", "Label", "RowViewModel", "PathError", "RowViewModel has no property 'Label'.", "Resolved", 1, now.AddMinutes(-5)),
            ], [new(1, now.AddSeconds(-30), "System.Windows.Data Error: 40 : BindingExpression path error: 'CanSave' property not found", 5)], true),
        };
        await using var server = await McpTestServer.StartAsync([new WpfToolProvider(wpf, ide, ide)]);
        var agent = await server.ConnectAsync();

        var result = await agent.CallAsync("live_binding_failures");
        Assert.Equal(["b7", "t"], result.Items("failures").Select(f => f.Str("nodeId")));
        Assert.Equal(["active", "not_observed"], result.Items("failures").Select(f => f.Str("state")));
        Assert.Equal(("IsEnabled", "CanSave", "CartViewModel has no property 'CanSave'."), (result.Items("failures").First().Str("property"), result.Items("failures").First().Str("path"), result.Items("failures").First().Str("reason")));
        Assert.Equal((1, 1, 1), (result.GetProperty("active").GetInt32(), result.GetProperty("awaitingObservation").GetInt32(), result.GetProperty("resolved").GetInt32()));
        Assert.Contains("path error", result.Items("traces").Single().Str("message"));
        Assert.True(result.GetProperty("scanIncomplete").GetBoolean());
        Assert.Contains("Not every element's bindings were read", result.Str("note"));
        Assert.Equal(1, wpf.Refreshes);

        Assert.Equal(3, (await agent.CallAsync("live_binding_failures", new { includeResolved = true })).Items("failures").Count());
        var page = await agent.CallAsync("live_binding_failures", new { limit = 1 });
        Assert.Equal(1, page.GetProperty("nextOffset").GetInt32());
    }

    private static readonly WpfLiveApp App = new(4242, ".NET 10.0.1", false, "Connected");

    private static PreviewSnapshot Snapshot(bool success, byte[]? png, int width, int height, IReadOnlyList<PreviewDiagnostic> diagnostics, string? status = null) =>
        new(1, success, png, width, height, [new("n1", null, null, "UserControl", null, null, null, true)], diagnostics, status);

    private static InspectionNode Node(string id, string? parent, string type, string? name, string? window = null, string? logicalParent = "same") =>
        new(id, parent, logicalParent == "same" ? parent : logicalParent, 1, type, name, new(0, 0, 100, 20), true, window);

    private static InspectionProperty Property(string name, string type, string value, string source, string owner = "System.Windows.FrameworkElement", InspectionBinding? binding = null) =>
        new(name, owner, "PresentationFramework", type, value, source, binding is not null, false, false, binding);

    private sealed class FakeWpf : IWpfHost
    {
        public List<WpfRenderCall> Calls { get; } = [];
        public Func<WpfRenderCall, WpfRender> Render { get; set; } = _ => new(Snapshot(true, Png, 2, 1, []), false, false, "Source preview", []);
        public WpfLiveTree? Tree { get; set; }
        public WpfLiveElement? Element { get; set; }
        public WpfLiveBindings? Bindings { get; set; }
        public string? InspectFailure { get; set; }
        public List<string> Inspected { get; } = [];
        public int Refreshes { get; private set; }

        public Task<WpfRender> RenderAsync(WpfRenderCall call, CancellationToken cancellationToken)
        {
            lock (Calls) Calls.Add(call);
            return Task.FromResult(Render(call));
        }

        public Task<WpfLiveTree?> GetLiveTreeAsync(bool refresh, CancellationToken cancellationToken)
        {
            if (refresh && Tree is not null) Refreshes++;
            return Task.FromResult(Tree);
        }

        public Task<WpfLiveElement?> InspectLiveAsync(string nodeId, CancellationToken cancellationToken)
        {
            if (InspectFailure is not null) throw new InvalidOperationException(InspectFailure);
            if (Element is not null) Inspected.Add(nodeId);
            return Task.FromResult(Element);
        }

        public Task<WpfLiveBindings?> GetLiveBindingsAsync(bool refresh, CancellationToken cancellationToken)
        {
            if (refresh && Bindings is not null) Refreshes++;
            return Task.FromResult(Bindings);
        }
    }
}
