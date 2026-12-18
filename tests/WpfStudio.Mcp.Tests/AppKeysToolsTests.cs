using System.Text.Json;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The keyboard map tool as an agent meets it: a real server over HTTP and a map the test describes by hand. Reading the map from
/// XAML and C# is the Workspace suite's subject; here it is what the tool adds: its arguments, its bounds and the shape of its answer.
/// </summary>
public sealed class AppKeysToolsTests
{
    private sealed class FakeKeys : IAppKeysMcpHost
    {
        public List<AppKeysMcpQuery> Queries { get; } = [];
        public Func<AppKeysMcpQuery, AppKeysMcpMap?> Answer { get; set; } = Shop;

        public Task<AppKeysMcpMap?> ReadAsync(AppKeysMcpQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult(Answer(query));
        }
    }

    private static readonly string[] ShopProjects = ["Admin", "Shop"];
    private static readonly AppKeysMcpRoot Main = new("MainWindow", "Window", "C:/Shop/MainWindow.xaml");
    private static readonly AppKeysMcpRoot Orders = new("OrdersView", "UserControl", "C:/Shop/OrdersView.xaml");

    /// <summary>The map of two projects, answering by name as the IDE does, ignoring case.</summary>
    private static AppKeysMcpMap Shop(AppKeysMcpQuery query)
    {
        var project = ShopProjects.FirstOrDefault(name => name.Equals(query.Project, StringComparison.OrdinalIgnoreCase));
        AppKeysMcpRoot[] roots = [Main, Orders];
        var root = roots.FirstOrDefault(item => item.Name.Equals(query.Root, StringComparison.OrdinalIgnoreCase));
        AppKeysMcpKey[] keys =
        [
            new("Alt+F", AppKeysMcpKind.AccessKey, "the menu item \"File\"", Main.Path, 4, 18, "MainWindow", "the menu bar", "Shop"),
            new("Ctrl+S", AppKeysMcpKind.KeyBinding, "SaveCommand", Main.Path, 3, 6, "MainWindow", "MainWindow", "Shop"),
            new("Ctrl+S", AppKeysMcpKind.MenuText, "PrintCommand", Main.Path, 5, 20, "MainWindow", "the menu \"File\"", "Shop"),
            new("Delete", AppKeysMcpKind.KeyBinding, "RemoveCommand", Orders.Path, 2, 8, "OrdersView", "ListBox#Orders", "Shop"),
        ];
        AppKeysMcpFinding[] findings =
        [
            new("XAMLKEY005", ProblemSeverity.Warning, "The menu shows Ctrl+S, but here Ctrl+S runs SaveCommand, not PrintCommand.", "Show the gesture that runs PrintCommand.", Main.Path, 5, 20, "Ctrl+S"),
            new("XAMLKEY007", ProblemSeverity.Info, "While the ListBox has focus it handles Delete itself.", "Bind it on the ListBox.", Orders.Path, 2, 8, "Delete"),
        ];
        AppKeysMcpKeyState[]? grid = query.FreeWith is null ? null :
        [
            new("Ctrl+A", AppKeysMcpKeyUse.HandledByControl, "Ctrl+A: a text box in MainWindow handles it while it has focus (selects all its text)."),
            new("Ctrl+B", AppKeysMcpKeyUse.Free, "Ctrl+B is free in MainWindow. Copy it to get a KeyBinding for it."),
            new("Ctrl+S", AppKeysMcpKeyUse.Taken, "Ctrl+S: taken by SaveCommand (MainWindow.xaml:3)."),
            new("Ctrl+K", AppKeysMcpKeyUse.Free, "Ctrl+K is free in MainWindow. Copy it to get a KeyBinding for it."),
        ];
        if (root is not null) keys = [.. keys.Where(key => key.Root == root.Name)];
        return new(ShopProjects, project, root?.Name, roots, keys, findings, grid, [], false);
    }

    [Fact]
    public async Task TheToolOnlyReadsAndIsOfferedAtTheReadLevel()
    {
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(new FakeKeys())], allowControl: false);
        var agent = await server.ConnectAsync();
        var tool = Assert.Single(await agent.ListToolsAsync());
        Assert.Equal("wpf_key_map", tool.Name);
        Assert.True(tool.ProtocolTool.Annotations is { ReadOnlyHint: true, OpenWorldHint: false, IdempotentHint: true });
        Assert.NotNull(tool.ProtocolTool.OutputSchema);
        Assert.Contains("freeWith", agent.ServerInstructions);
        var arguments = tool.ProtocolTool.InputSchema.GetProperty("properties");
        Assert.Equal(["findingsOnly", "freeWith", "project", "root"], arguments.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnAgentReadsTheKeysWhereTheyAreWrittenAndTheirProblems()
    {
        var keys = new FakeKeys();
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map");

        Assert.Equal(new AppKeysMcpQuery(null, null, null), keys.Queries.Single());
        Assert.Equal(("every WPF project", 4, 2, 0, 1, false), (map.Str("scope"), Int(map, "totalKeys"), Int(map, "totalFindings"), Int(map, "errors"), Int(map, "warnings"), map.GetProperty("truncated").GetBoolean()));
        var save = map.Items("keys").ElementAt(1);
        Assert.Equal(("Ctrl+S", "key_binding", "SaveCommand", "C:/Shop/MainWindow.xaml", 3, 6, "MainWindow"),
            (save.Str("gesture"), save.Str("kind"), save.Str("does"), save.Str("path"), Int(save, "line"), Int(save, "column"), save.Str("root")));
        Assert.Equal("access_key", map.Items("keys").First().Str("kind"));
        var contradicts = map.Items("findings").First();
        Assert.Equal(("XAMLKEY005", "warning", "Show the gesture that runs PrintCommand.", "Ctrl+S", 5), (contradicts.Str("rule"), contradicts.Str("severity"), contradicts.Str("fix"), contradicts.Str("gesture"), Int(contradicts, "line")));
        Assert.Equal(["MainWindow", "OrdersView"], map.Items("roots").Select(root => root.Str("name")));
        Assert.Equal(ShopProjects, map.Items("projects").Select(project => project.GetString()));
        Assert.False(map.TryGetProperty("freeKeys", out _));
        Assert.False(map.TryGetProperty("notes", out _));
    }

    [Fact]
    public async Task AProjectAndARootNarrowTheMapAndAreCheckedAgainstWhatThereIs()
    {
        var keys = new FakeKeys();
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map", new { project = "  shop ", root = "ordersview" });

        Assert.Equal(new AppKeysMcpQuery("shop", "ordersview", null), keys.Queries.Single());
        Assert.Equal("OrdersView in Shop", map.Str("scope"));
        Assert.Equal(["Delete"], map.Items("keys").Select(key => key.Str("gesture")));
        // What was named is not listed again to choose from.
        Assert.False(map.TryGetProperty("roots", out _));
        Assert.False(map.TryGetProperty("projects", out _));

        Assert.Contains("No WPF project is named 'Kiosk'. The WPF projects are: Admin, Shop.", await agent.FailAsync("wpf_key_map", new { project = "Kiosk" }));
        Assert.Contains("No window or view named 'Settings' has keys in Shop. Those that do: MainWindow, OrdersView.", await agent.FailAsync("wpf_key_map", new { project = "Shop", root = "Settings" }));
        Assert.Contains("project is at most 260 characters", await agent.FailAsync("wpf_key_map", new { project = new string('a', 261) }));
        Assert.Contains("root is a name, a file name or a path, without control characters", await agent.FailAsync("wpf_key_map", new { root = "Main\nWindow" }));
        // An empty name means every one.
        await agent.CallAsync("wpf_key_map", new { project = " ", root = "" });
        Assert.Equal(new AppKeysMcpQuery(null, null, null), keys.Queries.Last());
    }

    [Fact]
    public async Task FindingsOnlyLeavesTheKeysOut()
    {
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(new FakeKeys())]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map", new { findingsOnly = true });

        Assert.False(map.TryGetProperty("keys", out _));
        Assert.False(map.TryGetProperty("roots", out _));
        Assert.Equal(4, Int(map, "totalKeys"));
        Assert.Equal(["XAMLKEY005", "XAMLKEY007"], map.Items("findings").Select(finding => finding.Str("rule")));
    }

    [Fact]
    public async Task FreeWithAnswersWhichShortcutsAreFreeAndWhatUsesTheOthers()
    {
        var keys = new FakeKeys();
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map", new { root = "MainWindow", freeWith = " ctrl + Shift " });

        Assert.Equal(AppKeysMcpModifiers.Control | AppKeysMcpModifiers.Shift, keys.Queries.Single().FreeWith);
        Assert.Equal(["Ctrl+B", "Ctrl+K"], map.Items("freeKeys").Select(key => key.GetString()));
        Assert.Equal([("Ctrl+A", "handled_by_control"), ("Ctrl+S", "taken")], map.Items("usedKeys").Select(key => (key.Str("gesture"), key.Str("use"))));
        Assert.Contains("SaveCommand (MainWindow.xaml:3)", map.Items("usedKeys").Last().Str("why"));
        Assert.False(map.TryGetProperty("keys", out _));

        await agent.CallAsync("wpf_key_map", new { freeWith = "none" });
        Assert.Equal(AppKeysMcpModifiers.None, keys.Queries.Last().FreeWith);
        await agent.CallAsync("wpf_key_map", new { freeWith = "Control,Alt,Win" });
        Assert.Equal(AppKeysMcpModifiers.Control | AppKeysMcpModifiers.Alt | AppKeysMcpModifiers.Windows, keys.Queries.Last().FreeWith);

        Assert.Contains("'Hyper' is not one", await agent.FailAsync("wpf_key_map", new { freeWith = "Ctrl+Hyper" }));
        Assert.Contains("freeWith is at most 40 characters", await agent.FailAsync("wpf_key_map", new { freeWith = string.Join("+", Enumerable.Repeat("Ctrl", 9)) }));
        Assert.Equal(3, keys.Queries.Count);
    }

    [Fact]
    public async Task EveryListIsBoundedAndTruncatedSaysSo()
    {
        var keys = new FakeKeys
        {
            Answer = _ => new(ShopProjects, null, null, [.. Enumerable.Range(0, 130).Select(i => new AppKeysMcpRoot($"View{i}", "UserControl", $"C:/Shop/View{i}.xaml"))],
                [.. Enumerable.Range(0, 450).Select(i => new AppKeysMcpKey($"Ctrl+{i}", AppKeysMcpKind.KeyBinding, new string('d', 2000), "C:/Shop/MainWindow.xaml", i + 1, 1, "MainWindow", "MainWindow", "Shop"))],
                [.. Enumerable.Range(0, 150).Select(i => new AppKeysMcpFinding("XAMLKEY003", ProblemSeverity.Error, new string('m', 5000), "Remove one.", "C:/Shop/MainWindow.xaml", i + 1, 1))],
                null, [.. Enumerable.Range(0, 8).Select(i => $"note {i}")], false),
        };
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map");

        Assert.True(map.GetProperty("truncated").GetBoolean());
        Assert.Equal((450, 300), (Int(map, "totalKeys"), map.Items("keys").Count()));
        Assert.Equal((150, 100, 150), (Int(map, "totalFindings"), map.Items("findings").Count(), Int(map, "errors")));
        Assert.Equal(100, map.Items("roots").Count());
        Assert.True(map.Items("keys").First().Str("does").Length < 400);
        Assert.True(map.Items("findings").First().Str("message").Length < 700);
        var notes = map.Items("notes").Select(note => note.GetString()!).ToList();
        Assert.Equal(["note 0", "note 1", "note 2", "note 3", "note 4"], notes.Take(5));
        Assert.Contains("Only the first 300 of 450 keys are listed. Pass project or root to see the rest.", notes);
        Assert.Contains("Only the first 100 of 150 problems are listed, errors first. Pass project or root to see the rest.", notes);
        Assert.Contains("Only 100 of the 130 windows and views with keys are listed.", notes);
    }

    [Fact]
    public async Task AScanThatStoppedAtItsBudgetIsTruncated()
    {
        var keys = new FakeKeys { Answer = query => Shop(query) with { Truncated = true, Notes = ["Shop: read 4000 of 5200 files; the rest were left out, as were later projects."] } };
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        var map = await agent.CallAsync("wpf_key_map", new { findingsOnly = true });

        Assert.True(map.GetProperty("truncated").GetBoolean());
        Assert.StartsWith("Shop: read 4000 of 5200 files", map.Items("notes").Single().GetString());
    }

    [Fact]
    public async Task WithoutASolutionOrAWpfProjectTheToolSaysSo()
    {
        var keys = new FakeKeys { Answer = _ => null };
        await using var server = await McpTestServer.StartAsync([new AppKeysToolProvider(keys)]);
        var agent = await server.ConnectAsync();

        Assert.Contains("No solution is open in the IDE", await agent.FailAsync("wpf_key_map"));

        keys.Answer = _ => new([], null, null, [], [], [], null, [], false);
        var map = await agent.CallAsync("wpf_key_map", new { project = "Shop" });
        Assert.Equal(("no WPF project", 0, false), (map.Str("scope"), Int(map, "totalKeys"), map.GetProperty("truncated").GetBoolean()));
        Assert.Contains("No project of the open solution has XAML files", map.Items("notes").Single().GetString());
    }

    [Fact]
    public void ModifiersAreReadAsWpfWritesThem()
    {
        Assert.Null(AppKeysTools.Modifiers(null));
        Assert.Null(AppKeysTools.Modifiers("  "));
        Assert.Equal(AppKeysMcpModifiers.None, AppKeysTools.Modifiers("None"));
        Assert.Equal(AppKeysMcpModifiers.Alt, AppKeysTools.Modifiers("alt"));
        Assert.Equal(AppKeysMcpModifiers.Control | AppKeysMcpModifiers.Shift, AppKeysTools.Modifiers("Shift+Ctrl+Shift"));
        Assert.Throws<ModelContextProtocol.McpException>(() => AppKeysTools.Modifiers("Ctrl+S"));
    }

    private static int Int(JsonElement element, string name) => element.GetProperty(name).GetInt32();
}
