using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// How language servers start and end, and what they hear of and say meanwhile.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class ServerSessionTests(UiThread ui)
{
    [Fact]
    public Task StartsWithTheFirstFile() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one\r\ntwo", server);

        var start = await server.HearAsync("initialize");
        Assert.Equal(new Uri(file.Host.Workspace.PathOf("x")).AbsoluteUri[..^2], start["rootUri"]);
        Assert.Equal(Environment.ProcessId, start["processId"]);
        Assert.Equal("WpfStudio", start["clientInfo"]?["name"]);
        Assert.Equal(["initialize", "initialized", "textDocument/didOpen"], server.Methods);
        var opened = (await server.HearAsync("textDocument/didOpen"))["textDocument"];
        Assert.Equal(file.Uri, opened?["uri"]);
        Assert.Equal("script", opened?["languageId"]);
        Assert.Equal(1, opened?["version"]);
        Assert.Equal("one\r\ntwo", opened?["text"]);
        await ServedFile.WaitAsync(() => file.Launcher.IsReady);
    });

    [Fact]
    public Task OtherFilesDoNotStartIt() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var launcher = new ScriptedLauncher(new ScriptedServer());
        host.Get<ILanguageServers>().Add(launcher);
        host.Workspace.Open(new MemoryDocument(host.Workspace.PathOf("App", "a.cs"), ""));

        Assert.Null(launcher.Control);
    });

    [Fact]
    public Task HearsOfChanges() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one\r\ntwo", server);

        file.Document.Edit([new DocumentEdit(5, 3, "three")]);
        file.Host.Workspace.Change(file.Document);
        var change = await server.HearAsync("textDocument/didChange");
        Assert.Equal(2, change["textDocument"]?["version"]);
        var part = Assert.Single(Assert.IsType<JArray>(change["contentChanges"]));
        Assert.Equal("""{"start":{"line":1,"character":1},"end":{"line":1,"character":3}}""", part["range"]?.ToString(Newtonsoft.Json.Formatting.None));
        Assert.Equal("hree", part["text"]);

        await file.Host.Workspace.SaveAsync(file.Document);
        Assert.Equal("one\r\nthree", (await server.HearAsync("textDocument/didSave"))["text"]);
        file.Host.Workspace.Shut(file.Document);
        Assert.Equal(file.Uri, (await server.HearAsync("textDocument/didClose"))["textDocument"]?["uri"]);
    });

    [Fact]
    public Task GetsTheWholeTextWhenItWantsIt() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 1 }""" };
        await using var file = await ServedFile.OpenAsync("one", server);

        file.Document.Edit([new DocumentEdit(0, 3, "two")]);
        file.Host.Workspace.Change(file.Document);

        Assert.Equal("""[{"text":"two"}]""", (await server.HearAsync("textDocument/didChange"))["contentChanges"]?.ToString(Newtonsoft.Json.Formatting.None));
    });

    [Fact]
    public Task ShowsItsProblems() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one\r\ntwo", server);

        server.Tell("textDocument/publishDiagnostics", $$"""
            { "uri": "{{file.Uri.Replace(":/G", "%3A/G", StringComparison.Ordinal)}}", "diagnostics": [
              { "range": { "start": { "line": 1, "character": 0 }, "end": { "line": 1, "character": 3 } }, "severity": 2, "code": 7, "message": "Too short", "codeDescription": { "href": "https://example.com/7" } },
              { "range": { "start": { "line": 0, "character": 1 }, "end": { "line": 0, "character": 1 } }, "message": "Broken" } ] }
            """);
        await ServedFile.WaitAsync(() => file.Host.Workspace.All.Count == 2);

        Assert.Equal(
            [
                new IdeProblem(ProblemSeverity.Warning, "Too short") { Code = "7", File = file.Document.Path, Line = 2, Column = 1, Start = 5, Length = 3, HelpLink = "https://example.com/7" },
                new IdeProblem(ProblemSeverity.Error, "Broken") { File = file.Document.Path, Line = 1, Column = 2, Start = 1, Length = 1 }
            ],
            file.Host.Workspace.Found["Script"]);

        await (file.Launcher.Control?.StopAsync() ?? Task.CompletedTask);
        await ServedFile.WaitAsync(() => file.Host.Workspace.All.Count == 0);
        await server.HearAsync("exit");
        Assert.Equal(["shutdown", "exit"], server.Methods.TakeLast(2));
    });

    [Fact]
    public Task SaysWhenItHasCrashed() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);

        server.Crash();
        await ServedFile.WaitAsync(() => file.Host.Ide.InfoBar is not null);
        var bar = Assert.IsType<InfoBarContribution>(file.Host.Ide.InfoBar);
        Assert.Equal("Script: the language server has stopped.", bar.Text);

        await Assert.Single(bar.Actions).RunAsync();
        Assert.Equal(2, server.Starts);
        await server.HearAsync("textDocument/didOpen", 2);
    });

    [Fact]
    public Task SaysWhyItDidNotStart() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Get<ILanguageServers>().Add(new ScriptedLauncher(new ScriptedServer()) { Trouble = "Python is missing." });
        host.Workspace.Open(new MemoryDocument(host.Workspace.PathOf("App", "a.script"), ""));

        await ServedFile.WaitAsync(() => host.Ide.InfoBar is not null);
        Assert.Equal("Script: Python is missing.", host.Ide.InfoBar?.Text);
    });

    [Fact]
    public Task StartsAgainForAnotherSolution() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);

        await file.Host.Workspace.CloseAsync();

        Assert.Equal(JTokenType.Null, ((await server.HearAsync("initialize", 2))["rootUri"] ?? JValue.CreateNull()).Type);
        await server.HearAsync("textDocument/didOpen", 2);
    });

    [Fact]
    public Task AnswersItsQuestions() => ui.RunAsync(async () =>
    {
        var settings = Path.Combine(Directory.CreateTempSubdirectory("wpfstudio-settings-").FullName, "settings.json");
        await File.WriteAllTextAsync(settings, """{ "script.lint.level": 3, "script.size": 10, "other": true }""");
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server, new ServerDescription("Script", "Sample.Extension")
        {
            Sections = ["script"],
            SettingsFiles = [settings],
            Options = new { Depth = 2 }
        });

        Assert.Equal(2, (await server.HearAsync("initialize"))["initializationOptions"]?["depth"]);
        Assert.Equal("""{"script":{"lint":{"level":3},"size":10}}""", (await server.HearAsync("workspace/didChangeConfiguration"))["settings"]?.ToString(Newtonsoft.Json.Formatting.None));
        var answer = await server.AskAsync("workspace/configuration", """{ "items": [{ "section": "script.lint" }, { "section": "missing" }] }""");
        Assert.Equal("""[{"level":3},null]""", answer?.ToString(Newtonsoft.Json.Formatting.None));
        Assert.Equal("solution", (await server.AskAsync("workspace/workspaceFolders", "{}"))?[0]?["name"]);

        answer = await server.AskAsync("workspace/applyEdit", $$"""
            { "edit": { "changes": { "{{file.Uri}}": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "two" }] } } }
            """);
        Assert.Equal(true, answer?["applied"]);
        Assert.Equal("two", file.Document.Text);
    });

    [Fact]
    public Task PassesOnWhatItSays() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);

        server.Tell("window/logMessage", """{ "type": 4, "message": "Reading" }""");
        await ServedFile.WaitAsync(() => file.Host.Ide.Outputs.GetValueOrDefault("Script") == "Reading" + Environment.NewLine);

        var answer = server.AskAsync("window/showMessageRequest", """{ "type": 3, "message": "Install it?", "actions": [{ "title": "Yes" }, { "title": "No" }] }""");
        await ServedFile.WaitAsync(() => file.Host.Ide.InfoBar is not null);
        Assert.Equal("Script: Install it?", file.Host.Ide.InfoBar?.Text);
        await (file.Host.Ide.InfoBar?.Actions[1].RunAsync() ?? Task.CompletedTask);
        Assert.Equal("No", (await answer)?["title"]);
    });

    [Fact]
    public Task HearsOfOtherFiles() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server, new ServerDescription("Script", "Sample.Extension") { WatchedFiles = ["**/*.script"] });

        await File.WriteAllTextAsync(file.Host.Workspace.PathOf("App", "b.txt"), "");
        await File.WriteAllTextAsync(file.Host.Workspace.PathOf("App", "b.script"), "");

        var changes = (await server.HearAsync("workspace/didChangeWatchedFiles"))["changes"];
        Assert.Equal(new Uri(file.Host.Workspace.PathOf("App", "b.script")).AbsoluteUri, Assert.Single(Assert.IsType<JArray>(changes))["uri"]);
        Assert.Equal(1, changes?[0]?["type"]);
    });
}
