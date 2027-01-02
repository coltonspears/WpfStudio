using System.Collections.Concurrent;
using WpfStudio.App.Services;
using WpfStudio.Core.Text;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Snippets that extensions bring.
/// </summary>
public sealed class ExtensionSnippetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-ExtensionSnippets-").FullName;
    private readonly IReadOnlyList<CodeSnippet> _before = SnippetCatalog.User;

    public void Dispose()
    {
        SnippetCatalog.User = _before;
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task YourOwnSnippetWinsOverOneOfAnExtension()
    {
        var mine = WriteFolder("data/snippets", "zzsame", "mine");
        var theirs = WriteFolder("extension", "zzsame", "theirs");
        WriteFolder("extension", "zztheirs", "more");
        var reports = new ConcurrentQueue<string>();
        using var library = new UserSnippetLibrary(Path.Combine(_root, "data"), () => null, new InlineDispatcher(), reports.Enqueue);

        library.SetExtensionFolders([theirs]);
        Assert.False(library.IsStarted);
        var load = await library.ReloadAsync();

        Assert.NotNull(load);
        Assert.Equal(["mine", "more"], load.Snippets.Select(snippet => snippet.Body));
        Assert.Equal([SnippetSource.Personal, SnippetSource.Extension], load.Snippets.Select(snippet => snippet.Source));
        Assert.Empty(reports);
        Assert.Equal(mine, library.PersonalFolder);
    }

    private string WriteFolder(string folder, string shortcut, string body)
    {
        var path = Path.GetFullPath(Path.Combine(_root, folder));
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, $"{shortcut}-{body}.snippet"), $"""
            <CodeSnippets xmlns="http://schemas.microsoft.com/VisualStudio/2005/CodeSnippet">
              <CodeSnippet Format="1.0.0">
                <Header><Title>{shortcut}</Title><Shortcut>{shortcut}</Shortcut><SnippetTypes><SnippetType>Expansion</SnippetType></SnippetTypes></Header>
                <Snippet><Code Language="CSharp"><![CDATA[{body}]]></Code></Snippet>
              </CodeSnippet>
            </CodeSnippets>
            """);

        return path;
    }
}
