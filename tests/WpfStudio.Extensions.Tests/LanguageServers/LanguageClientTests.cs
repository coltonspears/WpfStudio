using Microsoft.VisualStudio.ComponentModelHost;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Tests.Editing;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// Language servers that extensions start in the way of Visual Studio.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class LanguageClientTests(UiThread ui)
{
    [Fact]
    public Task AnswersTheEditor() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowFileAsync("a.script", "one", typeof(ScriptKind), typeof(ScriptClient));
        var client = ((IComponentModel)shown.Host.Get<ExtensionComposition>()).GetService<ScriptClient>();
        client.Server.Answers["textDocument/hover"] = _ => """{ "contents": "a number" }""";

        var opened = await client.Server.HearAsync("textDocument/didOpen");
        Assert.Equal("script", opened["textDocument"]?["languageId"]);
        Assert.Equal(3, (await client.Server.HearAsync("initialize"))["initializationOptions"]?["Depth"]);
        await ServedFile.WaitAsync(() => client.Calls.Count == 3);
        Assert.Equal(["loaded", "activated", "ready"], client.Calls);

        var helper = shown.Host.Get<IEnumerable<IHoverHelper>>().Single(helper => helper.GetType().Assembly == typeof(ILanguageServers).Assembly);
        Assert.Equal([new MarkdownText("A NUMBER")], await helper.DescribeAsync(new CodePlace(shown.Document.Path, 1)));

        Assert.Equal(6, await client.Server.AskAsync("script/double", "[3]"));
        await (client.Rpc?.NotifyAsync("script/hello") ?? Task.CompletedTask);
        await client.Server.HearAsync("script/hello");

        await client.EndAsync();
        await client.Server.HearAsync("exit");
        Assert.Equal(["shutdown", "exit"], client.Server.Methods.TakeLast(2));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task LeavesOtherFilesAlone() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowFileAsync("a.cs", "one", typeof(ScriptKind), typeof(ScriptClient));
        var client = ((IComponentModel)shown.Host.Get<ExtensionComposition>()).GetService<ScriptClient>();

        Assert.Empty(client.Calls);
        Assert.Empty(shown.Troubles);
    });
}
