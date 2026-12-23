using ModelContextProtocol.Protocol;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>The tools that document how a control is used, as an agent meets them: a real server over HTTP and a host that answers with what each test put in.</summary>
public sealed class McpUsageToolsTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    private static readonly PreviewBounds Nowhere = new(0, 0, 10, 10);

    [Fact]
    public async Task AControlIsDescribedWithItsPictureAndItsScript()
    {
        using var ide = new FakeIde();
        var usage = new FakeUsage(ide.Folder);
        await using var server = await McpTestServer.StartAsync([new UsageToolProvider(usage, ide)], allowControl: false);
        var agent = await server.ConnectAsync();
        // Making a video writes files, so only looking is offered to an agent that may only read.
        Assert.Equal(["xaml_usage_describe"], (await agent.ListToolsAsync()).Select(tool => tool.Name));

        var result = await agent.CallToolAsync("xaml_usage_describe", new Dictionary<string, object?> { ["path"] = "src/Shop/CartView.xaml", ["control"] = " RatingBar ", ["markup"] = "<c:RatingBar Value='3' />" });
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(Png, Assert.Single(result.Content.OfType<ImageContentBlock>()).DecodedData.ToArray());
        Assert.Equal(new UsageCall(ide.View, "RatingBar", "<c:RatingBar Value='3' />"), usage.Calls[0]);

        var json = await agent.CallAsync("xaml_usage_describe", new { path = ide.View });
        Assert.Equal(new UsageCall(ide.View), usage.Calls[1]);
        var target = json.Items("targets").Single();
        Assert.Equal(("Star3", "Button", "click", "disabled"), (target.Str("name"), target.Str("type"), target.Items("actions").Single().GetString(), target.Str("state")));
        Assert.Equal(("Value", "int", "3"), (json.Items("properties").Single().Str("name"), json.Items("properties").Single().Str("type"), json.Items("properties").Single().Str("value")));
        Assert.Equal(["Shop.RatingBar"], json.Items("controls").Select(name => name.GetString()));
        Assert.Equal(["Zira"], json.Items("voices").Select(name => name.GetString()));
        Assert.Equal("Rating a product", json.GetProperty("script").Str("title"));
        Assert.False(json.TryGetProperty("page", out _));

        usage.Fails = true;
        json = await agent.CallAsync("xaml_usage_describe", new { path = ide.View });
        Assert.False(json.GetProperty("rendered").GetBoolean());
        Assert.StartsWith("It could not be drawn: Unknown element.", json.Str("note"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVideoIsMadeFromTheStepsAndSaysWhichFailed()
    {
        using var ide = new FakeIde();
        var usage = new FakeUsage(ide.Folder);
        await using var server = await McpTestServer.StartAsync([new UsageToolProvider(usage, ide)]);
        var agent = await server.ConnectAsync();
        object arguments = new
        {
            path = ide.View,
            title = "Rating a product",
            summary = "Lets people rate.",
            control = "RatingBar",
            voice = "none",
            dark = true,
            state = "many",
            items = 40,
            width = 400,
            height = 120,
            properties = new[] { new { name = "Value", description = "The stars given." } },
            steps = new object[]
            {
                new { narration = "This is the rating bar." },
                new { narration = " Click the third star. ", action = "click", target = "Star3" },
                new { action = "set", target = "view", property = "Value", value = "5", hold = 2 }
            }
        };
        var json = await agent.CallAsync("xaml_usage_video", arguments);

        var (call, edit) = usage.Made.Single();
        Assert.Equal(new UsageCall(ide.View, "RatingBar", null, new(PreviewSampleState.Many, 0, 40), 400, 120), call);
        Assert.Equal(("Rating a product", "Lets people rate.", "", null, true), (edit.Title, edit.Summary, edit.Voice, edit.Captions, edit.Dark));
        Assert.Equal([new("This is the rating bar."), new("Click the third star.", PreviewDemoAction.Click, "Star3"), new PreviewDemoStep("", PreviewDemoAction.Set, "view", "Value", "5", 2)], edit.Steps!);
        Assert.Equal(new UsagePropertyNote("Value", "The stars given."), Assert.Single(edit.Properties!));

        Assert.EndsWith("README.md", json.Str("page"), StringComparison.Ordinal);
        Assert.Equal((12.3, 1.0), (json.Num("seconds"), json.Num("failedSteps")));
        Assert.Equal([null, "Star3: It is disabled.", null], json.Items("steps").Select(step => step.TryGetProperty("problem", out var problem) ? problem.GetString() : null));
        Assert.Equal("Click the third star.", json.Items("steps").ElementAt(1).Str("narration"));
        Assert.StartsWith("Steps with a problem were not done", json.Str("note"), StringComparison.Ordinal);
        Assert.True(json.GetProperty("imageAttached").GetBoolean());

        // Without anything but the view, the video is made again from the script as it is kept.
        await agent.CallAsync("xaml_usage_video", new { path = ide.View });
        Assert.Equal(new UsageEdit(null, null, null, null, null, null, null), usage.Made[1].Edit);
    }

    [Fact]
    public async Task StepsAreCheckedBeforeAnythingIsRecorded()
    {
        using var ide = new FakeIde();
        var usage = new FakeUsage(ide.Folder);
        await using var server = await McpTestServer.StartAsync([new UsageToolProvider(usage, ide)]);
        var agent = await server.ConnectAsync();
        Assert.Contains("Step 2 needs a target", await agent.FailAsync("xaml_usage_video", new { path = ide.View, steps = new object[] { new { narration = "Hello" }, new { action = "click" } } }), StringComparison.Ordinal);
        Assert.Contains("needs the property's name", await agent.FailAsync("xaml_usage_video", new { path = ide.View, steps = new object[] { new { action = "set", target = "Amount", value = "3" } } }), StringComparison.Ordinal);
        Assert.Contains("longer than 1000", await agent.FailAsync("xaml_usage_video", new { path = ide.View, steps = new object[] { new { narration = new string('a', 1001) } } }), StringComparison.Ordinal);
        Assert.Contains("1 to 60 steps", await agent.FailAsync("xaml_usage_video", new { path = ide.View, steps = Array.Empty<object>() }), StringComparison.Ordinal);
        Assert.Contains("items must be between", await agent.FailAsync("xaml_usage_video", new { path = ide.View, items = 501 }), StringComparison.Ordinal);
        Assert.Contains("between 32 and 2048", await agent.FailAsync("xaml_usage_video", new { path = ide.View, width = 8 }), StringComparison.Ordinal);
        Assert.Contains("outside the folder", await agent.FailAsync("xaml_usage_video", new { path = "../Other/View.xaml" }), StringComparison.Ordinal);
        Assert.Contains("not a XAML file", await agent.FailAsync("xaml_sample_values", new { path = "src/Shop/Cart.cs" }), StringComparison.Ordinal);
        Assert.Contains("needs a member", await agent.FailAsync("xaml_sample_values", new { path = ide.View, values = new[] { new { member = " ", values = new[] { "1" } } } }), StringComparison.Ordinal);
        Assert.Empty(usage.Made);
    }

    [Fact]
    public async Task SampleValuesAreListedAndWritten()
    {
        using var ide = new FakeIde();
        var usage = new FakeUsage(ide.Folder);
        await using var server = await McpTestServer.StartAsync([new UsageToolProvider(usage, ide)]);
        var agent = await server.ConnectAsync();
        var json = await agent.CallAsync("xaml_sample_values", new { path = ide.View });
        Assert.Null(usage.Written);
        var member = json.Items("members").Single();
        Assert.Equal(("Order.Customer", "string", false), (member.Str("member"), member.Str("type"), member.GetProperty("written").GetBoolean()));
        await agent.CallAsync("xaml_sample_values", new { path = ide.View, values = new[] { new { member = "Order.Customer", values = new[] { "Ada", "Grace" } } } });
        var written = Assert.Single(usage.Written!);
        Assert.Equal(("Order.Customer", "Ada/Grace"), (written.Member, string.Join('/', written.Values)));

        json = await agent.CallAsync("xaml_sample_values", new { path = ide.View, values = new object[] { new { member = "customer", values = new[] { "Ada" } }, new { member = "Order.Client", values = new[] { "Ada" } } } });
        Assert.StartsWith("This view shows no Order.Client.", json.Str("note"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEditKeepsWhatItDoesNotName()
    {
        var kept = new UsageScript("Old", [new("One.")], Summary: "For rating.", Voice: "Zira", Captions: false, Dark: true, Properties: [new("Value", "The stars.")]);
        var changed = new UsageEdit("New", null, null, "", null, null, null).ApplyTo(kept, "Rating bar", "Shop/CartView.xaml", "<c:RatingBar />");
        Assert.Equal(kept with { Title = "New", Voice = "", View = "Shop/CartView.xaml", Sample = "<c:RatingBar />" }, changed);
        var nothing = new UsageEdit(null, null, null, null, null, null, null);
        Assert.Equal("There is no script yet, so pass its steps.", Assert.Throws<InvalidOperationException>(() => nothing.ApplyTo(null, "Rating bar", "", null)).Message);
        Assert.Equal(("Rating bar", true), ((nothing with { Steps = [new("One.")] }).ApplyTo(null, "Rating bar", "", null).Title, (nothing with { Steps = [new("One.")] }).ApplyTo(null, "", "", null).Captions));
    }

    private sealed class FakeUsage(string folder) : IUsageHost
    {
        public List<UsageCall> Calls { get; } = [];
        public List<(UsageCall Call, UsageEdit Edit)> Made { get; } = [];
        public IReadOnlyList<PreviewSampleValue>? Written { get; private set; }
        public bool Fails { get; set; }
        private UsageFiles Files => UsageFiles.For(folder, "RatingBar");

        public Task<UsageView> DescribeAsync(UsageCall call, CancellationToken cancellationToken)
        {
            Calls.Add(call);
            var snapshot = Fails ? new PreviewSnapshot(1, false, null, 0, 0, [], [new("Unknown element.")]) : new(1, true, Png, 2, 1, [], []);
            PreviewDemoDescription description = Fails ? new(1, false)
                : new(1, true, "Shop.RatingBar", [new("Star3", "Button", [PreviewDemoAction.Click], Nowhere, "3", "disabled")], [new("Value", "int", "3")], []);
            return Task.FromResult(new UsageView(snapshot, description, "RatingBar", call.Control, call.Markup, ["Shop.RatingBar"], ["Zira"], new("Rating a product", [new("Rate it.")]), Files));
        }

        public Task<UsageMade> MakeAsync(UsageCall call, UsageEdit edit, IProgress<PreviewDemoStatus>? progress, CancellationToken cancellationToken)
        {
            Made.Add((call, edit));
            var script = edit.ApplyTo(new("Kept", [new("One."), new("Two."), new("Three.")]), "", "", null);
            return Task.FromResult(new UsageMade(Files, script, 12.34, [new(0, 4, null), new(4, 8, null, "Star3: It is disabled."), new(8, 12.34, null)], null, Png));
        }

        public Task<UsageSampleValues> SampleValuesAsync(string path, IReadOnlyList<PreviewSampleValue>? values, CancellationToken cancellationToken)
        {
            Written = values;
            return Task.FromResult(new UsageSampleValues(Path.Combine(folder, "wpfstudio.samples.json"), [new("Order", "Customer", "string", ["Name 1"], false)], null));
        }
    }
}
