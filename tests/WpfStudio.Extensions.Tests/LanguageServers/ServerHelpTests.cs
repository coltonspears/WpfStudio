using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// What language servers know about code, as the editor gets it.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class ServerHelpTests(UiThread ui)
{
    [Fact]
    public Task Entries() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 2, "completionProvider": { "triggerCharacters": ["."], "resolveProvider": true } }""" };
        server.Answers["textDocument/completion"] = _ => """
            { "isIncomplete": true, "items": [
              { "label": "zebra", "sortText": "2", "kind": 6, "commitCharacters": ["("], "data": 5 },
              { "label": "add", "labelDetails": { "detail": "(a)", "description": "math" }, "sortText": "1", "kind": 3, "insertText": "add(${1:a})$0", "insertTextFormat": 2,
                "additionalTextEdits": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } }, "newText": "use math\n" }] },
              { "label": "#all", "sortText": "3", "textEdit": { "newText": "#all", "range": { "start": { "line": 1, "character": 0 }, "end": { "line": 1, "character": 2 } } } } ] }
            """;
        server.Answers["completionItem/resolve"] = entry => new JObject(entry.Children<JProperty>())
        {
            ["detail"] = "a number",
            ["documentation"] = new JObject
            {
                ["kind"] = "markdown",
                ["value"] = "**" + entry["label"] + "**"
            }
        }.ToString();
        await using var file = await ServedFile.OpenAsync("one\n#a", server);
        var helper = file.Get<ICompletionHelper>();

        Assert.True(helper.Begins(file.At(6), 'a'));
        Assert.True(helper.Begins(file.At(6), '.'));
        Assert.False(helper.Begins(file.At(2), 'n'));
        var offer = Assert.IsType<CompletionOffer>(await helper.CompleteAsync(file.At(6), 'a'));

        Assert.Equal((5, 1, true), (offer.Start, offer.Length, offer.IsCut));
        Assert.Equal(["add(a)", "zebra", "#all"], offer.Items.Select(item => item.Text));
        Assert.Equal(["method", "local", null], offer.Items.Select(item => item.Kind));
        Assert.Equal("math", offer.Items[0].Note);
        Assert.True(offer.Items[1].IsTakenBy('('));
        Assert.Equal(new MarkdownText("```\na number\n```\n\n**zebra**"), await offer.Items[1].DescribeAsync());

        // Another letter was typed since, which belongs to the word.
        var change = await offer.Items[0].AcceptAsync(5, 2, null);
        Assert.Equal([new DocumentEdit(5, 2, "add(a)"), new DocumentEdit(0, 0, "use math\n")], change.Edits);
        change = await offer.Items[2].AcceptAsync(5, 2, null);
        Assert.Equal([new DocumentEdit(4, 3, "#all")], change.Edits);
    });

    [Fact]
    public Task AsksAboutTheLatestText() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 2, "hoverProvider": true }""" };
        server.Answers["textDocument/hover"] = _ => """{ "contents": [{ "language": "script", "value": "var one" }, "A *number*", { "kind": "plaintext", "value": "5 < 6" }] }""";
        await using var file = await ServedFile.OpenAsync("one", server);
        file.Document.Edit([new DocumentEdit(3, 0, " two")]);

        var texts = await file.Get<IHoverHelper>().DescribeAsync(file.At(5));

        Assert.Equal([new MarkdownText("```script\nvar one\n```"), new MarkdownText("A *number*"), "5 < 6"], texts);
        Assert.Equal(["textDocument/didChange", "textDocument/hover"], server.Methods.TakeLast(2));
        Assert.Equal(5, (await server.HearAsync("textDocument/hover"))["position"]?["character"]);
    });

    [Fact]
    public Task Calls() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "signatureHelpProvider": { "triggerCharacters": ["("], "retriggerCharacters": [","] } }""" };
        server.Answers["textDocument/signatureHelp"] = _ => """
            { "signatures": [{ "label": "f()" }, { "label": "f(a, b)", "documentation": "Adds", "parameters": [{ "label": [2, 3], "documentation": { "kind": "plaintext", "value": "first" } }, { "label": "b" }] }], "activeSignature": 1, "activeParameter": 1 }
            """;
        await using var file = await ServedFile.OpenAsync("f(1,", server);
        var helper = file.Get<ISignatureHelper>();

        Assert.True(helper.Begins(file.At(4), ','));
        var calls = Assert.IsType<CallSignatures>(await helper.FindAsync(file.At(4)));

        Assert.Equal((1, 1), (calls.Signature, calls.Parameter));
        Assert.Equal("Adds", calls.Signatures[1].Description);
        Assert.Equal([new CallParameter("a", "first"), new CallParameter("b", null)], calls.Signatures[1].Parameters);
    });

    [Fact]
    public Task Places() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "definitionProvider": true, "referencesProvider": {} }""" };
        await using var file = await ServedFile.OpenAsync("one", server);
        server.Answers["textDocument/definition"] = _ => $$"""{ "uri": "{{file.Uri}}", "range": { "start": { "line": 3, "character": 4 }, "end": { "line": 3, "character": 5 } } }""";
        server.Answers["textDocument/references"] = _ => $$"""
            [{ "targetUri": "{{file.Uri}}", "targetSelectionRange": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } } }, { "uri": "untitled:1", "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } } }]
            """;
        var helper = file.Get<INavigationHelper>();

        Assert.Equal([new CodeLocation(file.Document.Path, 4, 5)], await helper.FindDefinitionsAsync(file.At(0)));
        Assert.Equal([new CodeLocation(file.Document.Path, 1, 1)], await helper.FindUsesAsync(file.At(0)));
        Assert.Equal(true, (await server.HearAsync("textDocument/references"))["context"]?["includeDeclaration"]);
    });

    [Fact]
    public Task Actions() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "codeActionProvider": { "resolveProvider": true }, "executeCommandProvider": { "commands": ["script.note"] } }""" };
        await using var file = await ServedFile.OpenAsync("one", server);
        server.Answers["textDocument/codeAction"] = _ => """
            [{ "title": "Sort", "kind": "source" }, { "title": "Correct", "kind": "quickfix", "data": 1 }, { "title": "Never", "disabled": { "reason": "No" } }, { "title": "Note", "command": "script.note", "arguments": [1] }]
            """;
        server.Answers["codeAction/resolve"] = action => $$"""
            { "title": "{{action["title"]}}", "edit": { "documentChanges": [{ "textDocument": { "uri": "{{file.Uri}}", "version": 1 }, "edits": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "two" }] }] },
              "command": { "title": "After", "command": "script.note", "arguments": ["done"] } }
            """;
        server.Tell("textDocument/publishDiagnostics", $$"""{ "uri": "{{file.Uri}}", "diagnostics": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "message": "Wrong", "data": "x" }] }""");
        await ServedFile.WaitAsync(() => file.Host.Workspace.All.Count == 1);
        var helper = file.Get<IActionHelper>();

        Assert.Equal(CodeActionKind.Fix, await helper.ProbeAsync(file.At(1)));
        Assert.Equal("x", (await server.HearAsync("textDocument/codeAction"))["context"]?["diagnostics"]?[0]?["data"]);
        var actions = await helper.FindAsync(file.At(1));
        Assert.Equal(["Sort", "Correct", "Note"], actions.Select(action => action.Title));

        await actions[1].RunAsync(default);
        Assert.Equal("two", file.Document.Text);
        Assert.Equal("""{"command":"script.note","arguments":["done"]}""", (await server.HearAsync("workspace/executeCommand")).ToString(Newtonsoft.Json.Formatting.None));
        await actions[2].RunAsync(default);
        Assert.Equal(1, (await server.HearAsync("workspace/executeCommand", 2))["arguments"]?[0]);
    });

    [Fact]
    public Task Regions() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "textDocumentSync": 2, "foldingRangeProvider": true }""" };
        server.Answers["textDocument/foldingRange"] = _ => """[{ "startLine": 0, "endLine": 2 }, { "startLine": 1, "startCharacter": 1, "endLine": 2, "endCharacter": 0, "collapsedText": "two" }]""";
        await using var file = await ServedFile.OpenAsync("one\ntwo\nend", server);
        var helper = file.Get<IRegionHelper>();
        await ServedFile.WaitAsync(() => helper.Find(file.Document.Path).Count == 2);

        Assert.Equal([new CodeRegion(3, 11, "..."), new CodeRegion(5, 8, "two")], helper.Find(file.Document.Path));

        // Until the server has answered again, they move with the text.
        file.Document.Edit([new DocumentEdit(4, 0, "xx")]);
        Assert.Equal([new CodeRegion(3, 13, "..."), new CodeRegion(7, 10, "two")], helper.Find(file.Document.Path));
        var changed = new TaskCompletionSource();
        file.Host.Messenger.Register<RegionsChangedMessage>(changed, (_, _) => changed.TrySetResult());
        file.Host.Workspace.Change(file.Document);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        file.Host.Workspace.Shut(file.Document);
        Assert.Empty(helper.Find(file.Document.Path));
    });

    [Fact]
    public Task Rewrites() => ui.RunAsync(async () =>
    {
        var server = new ScriptedServer { Abilities = """{ "documentFormattingProvider": true, "documentRangeFormattingProvider": true, "renameProvider": { "prepareProvider": true } }""" };
        await using var file = await ServedFile.OpenAsync("one\n\ttwo", server);
        server.Answers["textDocument/formatting"] = _ => """[{ "range": { "start": { "line": 1, "character": 0 }, "end": { "line": 1, "character": 1 } }, "newText": "" }]""";
        server.Answers["textDocument/rename"] = question => $$"""{ "changes": { "{{file.Uri}}": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "{{question["newName"]}}" }] } }""";
        var helper = file.Get<IRewriteHelper>();

        Assert.Equal([new DocumentEdit(4, 1, "")], await helper.FormatAsync(file.At(0)));
        Assert.Equal("""{"tabSize":4,"insertSpaces":false}""", (await server.HearAsync("textDocument/formatting"))["options"]?.ToString(Newtonsoft.Json.Formatting.None));
        Assert.Equal([], await helper.FormatAsync(file.At(0) with { SelectionStart = 0, SelectionLength = 3 }));
        Assert.Equal(3, (await server.HearAsync("textDocument/rangeFormatting"))["range"]?["end"]?["character"]);
        var files = Assert.Single(await helper.RenameAsync(file.At(1), "first") ?? []);
        Assert.Equal(file.Document.Path, files.Path);
        Assert.Equal([new DocumentEdit(0, 3, "first")], files.Edits);
    });
}
