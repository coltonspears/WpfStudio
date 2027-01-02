using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The window as extensions see it.
/// </summary>
public sealed class IdeForExtensionsTests
{
    [Fact]
    public async Task PreviewTakesOverThePreviewTab()
    {
        await using var context = new ShellTestContext();
        var documents = context.Services.GetRequiredService<IIdeDocuments>();
        var first = await context.CreateFileAsync("first.txt", "1");
        var second = await context.CreateFileAsync("second.txt", "2");

        await documents.PreviewAsync(first);
        var shown = await documents.PreviewAsync(second);

        Assert.Equal(second, shown?.Path);
        Assert.True(Assert.Single(context.Shell.Documents).IsPreview);
    }

    [Fact]
    public async Task OpenedFileStaysBesideAPreview()
    {
        await using var context = new ShellTestContext();
        var documents = context.Services.GetRequiredService<IIdeDocuments>();
        var first = await context.CreateFileAsync("first.txt", "1");
        var second = await context.CreateFileAsync("second.txt", "2");

        await documents.OpenAsync(first);
        await documents.PreviewAsync(second);

        Assert.Equal([first, second], documents.Open.Select(document => document.Path));
    }

    [Fact]
    public async Task MissingFileHasNoPreview()
    {
        await using var context = new ShellTestContext();
        var documents = context.Services.GetRequiredService<IIdeDocuments>();

        Assert.Null(await documents.PreviewAsync(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.txt")));
        Assert.Empty(context.Shell.Documents);
    }

    [Fact]
    public async Task DocumentTellsWhatItsEditorConfigSays()
    {
        await using var context = new ShellTestContext();
        var documents = context.Services.GetRequiredService<IIdeDocuments>();
        var config = await context.CreateFileAsync(".editorconfig", "root = true\n[*.txt]\nmax_line_length = 90\n");
        var document = await documents.OpenAsync(await context.CreateFileAsync("notes.txt", "1"));
        var changes = new List<DocumentChange>();
        var messenger = context.Services.GetRequiredService<IMessenger>();
        messenger.Register<List<DocumentChange>, DocumentChangedMessage>(changes, (seen, message) => seen.Add(message.Change));
        var before = document?.Conventions["max_line_length"];

        var rules = Assert.IsAssignableFrom<IIdeDocument>(await documents.OpenAsync(config));
        rules.Edit([new DocumentEdit(0, rules.Text.Length, "root = true\n[*.txt]\nmax_line_length = 70\n")]);
        await documents.SaveAsync(rules);

        Assert.Equal("90", before);
        Assert.Equal("70", document?.Conventions["max_line_length"]);
        Assert.Contains(DocumentChange.Configured, changes);
    }

    [Fact]
    public async Task StateNamesTheRepository()
    {
        await using var context = new ShellTestContext();
        var states = new List<IdeState>();
        var messenger = new WeakReferenceMessenger();
        messenger.Register<List<IdeState>, IdeStateChangedMessage>(states, (seen, message) => seen.Add(message.State));
        new IdeStateWatcher(context.Shell, messenger).Start();

        context.Shell.Features.Git.RepositoryRoot = @"C:\Work";

        Assert.Equal(@"C:\Work", states.Last().Repository);
    }
}
