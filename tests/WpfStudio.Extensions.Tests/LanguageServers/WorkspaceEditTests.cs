using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// Changes that a server wants, when the text has moved on since.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class WorkspaceEditTests(UiThread ui)
{
    private const string FirstWord = """[{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "two" }]""";

    [Theory]
    [InlineData("1", false)]
    [InlineData("2", true)]
    [InlineData("3", false)]
    [InlineData("0", true)]
    [InlineData("null", true)]
    public Task ChangeIsMadeOnlyForThePresentVersion(string version, bool isMade) => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);
        file.Document.Edit([new DocumentEdit(3, 0, " more")]);
        file.Host.Workspace.Change(file.Document);
        await server.HearAsync("textDocument/didChange");

        var answer = await server.AskAsync("workspace/applyEdit", EditOf(file.Uri, version));

        Assert.Equal(isMade, answer?["applied"]);
        Assert.Equal(isMade ? "two more" : "one more", file.Document.Text);
    });

    [Theory]
    [InlineData("1")]
    [InlineData("null")]
    public Task ChangeIsNotMadeWhenTheServerLacksWhatWasTyped(string version) => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);
        file.Document.Edit([new DocumentEdit(0, 0, "x ")]);

        var answer = await server.AskAsync("workspace/applyEdit", EditOf(file.Uri, version));

        Assert.Equal(false, answer?["applied"]);
        Assert.Equal("x one", file.Document.Text);
    });

    [Theory]
    [InlineData("null")]
    [InlineData("7")]
    public Task ClosedFileHasNoVersionToCompare(string version) => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);
        var other = file.Host.Workspace.PathOf("App", "b.script");
        await File.WriteAllTextAsync(other, "one");

        var answer = await server.AskAsync("workspace/applyEdit", EditOf(new Uri(other).AbsoluteUri, version));

        Assert.Equal(true, answer?["applied"]);
        Assert.Equal("two", file.Host.Workspace.Find(other)?.Text);
    });

    [Fact]
    public Task NothingIsChangedWhenTextIsTypedWhileAnotherFileOpens() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer();
        await using var file = await ServedFile.OpenAsync("one", server);
        var other = file.Host.Workspace.PathOf("App", "b.script");
        await File.WriteAllTextAsync(other, "one");
        file.Host.Messenger.Register<DocumentChangedMessage>(this, (_, message) =>
        {
            if (message is { Change: DocumentChange.Opened } && message.Document.Path == other)
            {
                file.Document.Edit([new DocumentEdit(0, 0, "x ")]);
            }
        });

        var answer = await server.AskAsync("workspace/applyEdit", $$"""
            { "edit": { "changes": { "{{file.Uri}}": {{FirstWord}}, "{{new Uri(other).AbsoluteUri}}": {{FirstWord}} } } }
            """);

        Assert.Equal(false, answer?["applied"]);
        Assert.Equal("x one", file.Document.Text);
        Assert.Equal("one", file.Host.Workspace.Find(other)?.Text);
    });

    [Fact]
    public Task ActionForAnEarlierTextIsNotRun() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 2, "codeActionProvider": true }""" };
        await using var file = await ServedFile.OpenAsync("one", server);
        server.Answers["textDocument/codeAction"] = _ => $$"""[{ "title": "Correct", "kind": "quickfix", "edit": { "changes": { "{{file.Uri}}": {{FirstWord}} } } }]""";
        var action = Assert.Single(await file.Get<IActionHelper>().FindAsync(file.At(0)));
        file.Document.Edit([new DocumentEdit(0, 0, "x ")]);
        file.Host.Workspace.Change(file.Document);
        await server.HearAsync("textDocument/didChange");

        await action.RunAsync(default);

        Assert.Equal("x one", file.Document.Text);
        Assert.Contains("Correct: the change could not be made.", file.Host.Ide.Outputs.GetValueOrDefault("Script"), StringComparison.Ordinal);
    });

    [Fact]
    public Task RenameKnowsWhatWasTypedInOtherFiles() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 2, "renameProvider": true }""" };
        await using var file = await ServedFile.OpenAsync("one", server);
        var other = new MemoryDocument(file.Host.Workspace.PathOf("App", "b.script"), "one");
        file.Host.Workspace.Open(other);
        await server.HearAsync("textDocument/didOpen", 2);
        other.Edit([new DocumentEdit(0, 0, "x ")]);
        server.Answers["textDocument/rename"] = _ => $$"""
            { "changes": { "{{new Uri(other.Path).AbsoluteUri}}": [{ "range": { "start": { "line": 0, "character": 2 }, "end": { "line": 0, "character": 5 } }, "newText": "two" }] } }
            """;

        var files = await file.Get<IRewriteHelper>().RenameAsync(file.At(0), "two");

        Assert.Equal("x ", (await server.HearAsync("textDocument/didChange"))["contentChanges"]?[0]?["text"]);
        Assert.Equal([new DocumentEdit(2, 3, "two")], Assert.Single(files ?? []).Edits);
    });

    private static string EditOf(string uri, string version) => $$"""
        { "edit": { "documentChanges": [{ "textDocument": { "uri": "{{uri}}", "version": {{version}} }, "edits": {{FirstWord}} }] } }
        """;
}
