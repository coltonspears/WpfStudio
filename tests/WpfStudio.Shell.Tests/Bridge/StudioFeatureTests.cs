using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Extensions.Bridge;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Bridge;
using WpfStudio.Bridge.Agents;
using WpfStudio.Bridge.Code;
using WpfStudio.Bridge.Performance;
using WpfStudio.Bridge.Xaml;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Mcp;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests.Bridge;

/// <summary>
/// What extensions can use in WpfStudio and not in Visual Studio.
/// </summary>
public sealed class StudioFeatureTests
{
    private const string View = "<Window><Button x:Name=\"Save\" /></Window>";

    [Fact]
    public async Task EveryFeatureIsOffered()
    {
        await using var context = new ShellTestContext();

        var features = context.Services.GetServices<IStudioFeature>().ToList();

        Assert.Single(features.OfType<IXamlDesigner>());
        Assert.Single(features.OfType<IXamlPreviews>());
        Assert.Single(features.OfType<ILiveApp>());
        Assert.Single(features.OfType<IBindingProblems>());
        Assert.Single(features.OfType<IPerformanceTraces>());
        Assert.Single(features.OfType<IAgentTools>());
        Assert.Single(features.OfType<ILineSuggestions>());
    }

    [Fact]
    public Task DesignerShowsAFileAndItsElements()
    {
        var preview = new DrawnPreview();

        return ShellTestContext.OnUiThreadAsync(
            async context =>
            {
                var designer = Designer(context);
                var path = await context.CreateFileAsync("MainWindow.xaml", View);
                Assert.Null(await designer.ReadAsync());

                Assert.True(await designer.OpenAsync(path));
                await UntilAsync(() => context.Shell.Designer.IsCurrent);

                var state = await designer.ReadAsync();
                Assert.NotNull(state);
                Assert.Equal(path, state.Path);
                Assert.Equal([1, 2, 3], state.Picture);
                Assert.Equal(["window", "button"], state.Elements.Select(element => element.Id));
                Assert.Equal(new ElementSource(path, 1, 9), state.Elements[1].Source);
                Assert.Equal(["The property Titel was not found."], state.Problems);
            },
            services => services.AddSingleton<IPreviewClient>(preview));
    }

    [Fact]
    public Task PropertiesAreThoseOfTheElementJustSelected()
    {
        var answer = new TaskCompletionSource();
        var preview = new DrawnPreview { Inspecting = answer.Task };

        return ShellTestContext.OnUiThreadAsync(
            async context =>
            {
                var designer = Designer(context);
                await designer.OpenAsync(await context.CreateFileAsync("MainWindow.xaml", View));
                await UntilAsync(() => context.Shell.Designer.IsCurrent);
                var changes = 0;
                using var following = designer.Follow(() => changes++);

                Assert.False(await designer.SelectAsync("gone"));
                Assert.True(await designer.SelectAsync("button"));
                var reading = designer.ReadPropertiesAsync();
                Assert.False(reading.IsCompleted);
                answer.SetResult();

                Assert.Equal(new ElementProperty("Content", "System.Object", "Save", "Local", "Title", "Active"), Assert.Single(await reading));
                Assert.Equal("button", (await designer.ReadAsync())?.SelectedId);
                Assert.NotEqual(0, changes);
            },
            services => services.AddSingleton<IPreviewClient>(preview));
    }

    [Fact]
    public async Task PreviewTakesTheSizeOfTheViewUnlessOneIsAskedFor()
    {
        var views = new FakeViews();
        var previews = new StudioPreviews(views);

        var drawn = await previews.DrawAsync(new XamlPreviewRequest(@"C:\View.xaml"));
        Assert.True(views.Call?.SizeToRoot);
        Assert.Equal((300, 200), (drawn.Width, drawn.Height));
        Assert.Equal(["Empty list"], drawn.Scenarios);
        Assert.Equal(["A brush is missing."], drawn.Problems);

        await previews.DrawAsync(new XamlPreviewRequest(@"C:\View.xaml") { Width = 400 });
        Assert.False(views.Call?.SizeToRoot);
        Assert.Equal(400, views.Call?.Width);
    }

    [Fact]
    public async Task RunningApplicationShowsItsElements()
    {
        var views = new FakeViews();
        var app = new StudioLiveApp(views);

        Assert.Equal("Shop.MainWindow", Assert.Single(await app.ReadAsync() ?? []).Type);
        Assert.Null(await app.ReadPropertiesAsync("gone"));

        views.IsRunning = false;
        Assert.Null(await app.ReadAsync());
    }

    [Fact]
    public async Task BindingProblemsComeFromTheCodeAndTheRunningApplication()
    {
        await using var context = new ShellTestContext();
        context.Shell.Diagnostics.Add(new WorkspaceDiagnostic("XAMLBIND001", "Order has no property Totl.", "Warning", @"C:\View.xaml", 4, 9, 0, 1));
        context.Shell.Diagnostics.Add(new WorkspaceDiagnostic("CS0103", "Unknown name.", "Error", @"C:\A.cs", 1, 1, 0, 1));

        var problems = await new StudioBindingProblems(context.Shell, new FakeViews(), context.Dispatcher).FindAsync();

        Assert.Equal([BindingProblemOrigin.Code, BindingProblemOrigin.RunningApp], problems.Select(problem => problem.Origin));
        Assert.Equal(new ElementSource(@"C:\View.xaml", 4, 9), problems[0].Source);
        Assert.Equal(("TextBlock #Total", "Text", "Sum"), (problems[1].Element, problems[1].Property, problems[1].BindingPath));
    }

    [Fact]
    public async Task HotMethodsComeFromTheOpenRecordings()
    {
        var profiler = new FakeTraceProfiler();
        var traces = new StudioTraces(profiler, new InlineDispatcher());
        var changes = 0;
        using (traces.Follow(() => changes++))
        {
            await profiler.OpenTraceAsync(@"C:\Shop.nettrace");
            profiler.Raise(new TraceChange(TraceChangeKind.TraceOpened, "trace-1"));
            profiler.Raise(new TraceChange(TraceChangeKind.RecordingStarted, "recording-1"));
        }

        profiler.Raise(new TraceChange(TraceChangeKind.TraceClosed, "trace-1"));

        var trace = Assert.Single(await traces.ListAsync());
        Assert.Equal(("Shop", TimeSpan.FromSeconds(2)), (trace.ProcessName, trace.Duration));
        Assert.Contains(await traces.FindHotMethodsAsync(trace.Id), method => method.Method == "Shop.Orders.Hash(int)" && method.IsOwnCode);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task ToolOfAnExtensionReachesAgents()
    {
        await using var context = new ShellTestContext();
        var tools = context.Services.GetServices<IStudioFeature>().OfType<IAgentTools>().Single();
        var server = context.Services.GetRequiredService<McpServerController>();
        await server.InitializeAsync();
        await server.ApplyAsync(configuration => configuration with { Enabled = true, Port = FreePort() });
        Assert.True(server.IsRunning, server.Error);

        var added = tools.Add(new AgentTool("greet", "Greets somebody.", ([Description("Who to greet.")] string name) => $"Hello, {name}!"));
        Assert.Throws<ArgumentException>(() => tools.Add(new AgentTool("greet", "Greets too.", () => "Hi")));
        Assert.Throws<ArgumentException>(() => tools.Add(new AgentTool("Say hello", "Greets too.", () => "Hi")));
        await UntilAsync(() => server.ToolNames.Contains("ext_greet"));

        await using (var client = await ConnectAsync(server))
        {
            var answer = await client.CallToolAsync("ext_greet", new Dictionary<string, object?> { ["name"] = "Ada" });
            Assert.Equal("Hello, Ada!", Assert.IsType<TextContentBlock>(Assert.Single(answer.Content)).Text);
        }

        added.Dispose();
        await UntilAsync(() => server.IsRunning && !server.ToolNames.Contains("ext_greet"));
    }

    [Fact]
    public async Task ToolThatChangesThingsNeedsThePermission()
    {
        await using var context = new ShellTestContext();
        var tools = context.Services.GetRequiredService<StudioAgentTools>();

        tools.Add(new AgentTool("rename", "Renames a file.", () => "Done") { Access = AgentAccess.Control });

        var made = Assert.Single(tools.CreateTools(new StudioMcpOptions { Token = "", TraceDirectory = "" }));
        Assert.Equal(McpAccess.Control, made.Access);
        Assert.False(made.Tool.ProtocolTool.Annotations?.ReadOnlyHint);
    }

    [Fact]
    public async Task LineComesFromTheExtensionThatKnowsTheFile()
    {
        await using var context = new ShellTestContext();
        var suggestions = context.Services.GetServices<IStudioFeature>().OfType<ILineSuggestions>().Single();
        context.Services.GetRequiredService<CodeHelp>().Begin();
        await context.Shell.OpenDocumentAsync(await context.CreateFileAsync("notes.txt", "Dear "));
        var editor = Assert.Single(context.Shell.Documents);
        Assert.False(editor.SuggestsLines);

        using (suggestions.Add(new NameSuggester()))
        {
            Assert.True(editor.SuggestsLines);
            Assert.Equal("Ada,", await editor.SuggestLineAsync(5));
        }

        Assert.False(editor.SuggestsLines);
        Assert.Null(await suggestions.SuggestAsync(new LineBeingTyped("a.cs", "var x", 5)));
    }

    private static StudioDesigner Designer(ShellTestContext context) =>
        new(context.Shell, context.Services.GetRequiredService<IIdeDocuments>(), context.Services.GetRequiredService<IUiDispatcher>());

    private static async Task UntilAsync(Func<bool> isTrue)
    {
        for (var turn = 0; turn < 1000 && !isTrue(); turn++)
        {
            await Task.Delay(10);
        }

        Assert.True(isTrue());
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Task<McpClient> ConnectAsync(McpServerController server) => McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = server.Endpoint,
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {server.Token}" }
    }));

    private sealed class NameSuggester : ILineSuggester
    {
        public bool Knows(string path) => path.EndsWith(".txt", StringComparison.Ordinal);

        public Task<string?> SuggestAsync(LineBeingTyped line, CancellationToken cancellationToken = default) =>
            Task.FromResult(line.Text[..line.Caret].EndsWith("Dear ", StringComparison.Ordinal) ? "Ada," : null);
    }
}
