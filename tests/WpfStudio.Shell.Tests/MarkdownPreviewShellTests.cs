using WpfStudio.App.Features.MarkdownPreview;
using WpfStudio.Core.Text.Markdown;

namespace WpfStudio.Shell.Tests;

public sealed class MarkdownPreviewShellTests
{
    /// <summary>Waits for a condition with a deadline far above the 250 ms pause the preview waits for; never a fixed sleep.</summary>
    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public Task ThePreviewHoldsTheHeadingAndTableAndFollowsTyping() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var path = await test.CreateFileAsync("README.md", "# Title\n\n| Key | Value |\n|:----|------:|\n| a | 1 |\n");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        Assert.True(editor.IsMarkdown);
        var preview = editor.MarkdownPreview!;
        Assert.Same(preview, editor.MarkdownPreview);
        Assert.False(preview.IsShown);
        Assert.Equal("Preview", preview.ChipLabel);
        // Nothing is parsed until the preview is shown.
        Assert.Empty(preview.Document.Blocks);

        preview.CycleCommand.Execute(null);

        Assert.Equal(MarkdownPreviewMode.Split, preview.Mode);
        Assert.Equal("Preview only", preview.ChipLabel);
        await UntilAsync(() => preview.Document.Blocks.OfType<MarkdownTable>().Any());
        var heading = Assert.IsType<MarkdownHeading>(preview.Document.Blocks[0]);
        Assert.Equal("Title", MarkdownDocument.PlainText(heading.Content));
        var table = preview.Document.Blocks.OfType<MarkdownTable>().Single();
        Assert.Equal([MarkdownAlignment.Left, MarkdownAlignment.Right], table.Alignments);
        Assert.True(preview.IsLive);

        editor.State.Content += "\n## Added later\n";
        await UntilAsync(() => preview.Document.Blocks.OfType<MarkdownHeading>().Count() == 2);
        Assert.Equal(7, preview.Document.Blocks[^1].Line);

        preview.CycleCommand.Execute(null);
        Assert.Equal(MarkdownPreviewMode.Preview, preview.Mode);
        Assert.Equal("Text", preview.ChipLabel);
        preview.CycleCommand.Execute(null);
        Assert.False(preview.IsShown);
    });

    [Fact]
    public Task TheShellCommandTogglesOnlyMarkdownTabs() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var code = await test.CreateFileAsync("Program.cs", "class Program { }\n");
        await test.Shell.OpenDocumentAsync(code);
        Assert.Null(test.Shell.ActiveDocument!.MarkdownPreview);
        test.Shell.ToggleMarkdownPreviewCommand.Execute(null);
        Assert.Equal("Open a Markdown file to preview it", test.Shell.Status);

        var notes = await test.CreateFileAsync("docs/notes.markdown", "Some *notes*.\n");
        await test.Shell.OpenDocumentAsync(notes);
        test.Shell.ToggleMarkdownPreviewCommand.Execute(null);

        var preview = test.Shell.ActiveDocument!.MarkdownPreview!;
        Assert.Equal(MarkdownPreviewMode.Split, preview.Mode);
        await UntilAsync(() => preview.Document.Blocks.Count == 1);
    });

    [Fact]
    public Task LinksOpenInTheBrowserOrInWpfStudio() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var guide = Path.GetFullPath(await test.CreateFileAsync("docs/guide.md", "# Guide\n"));
        var readme = await test.CreateFileAsync("README.md", "[web](https://example.com/a) and [guide](docs/guide.md#start)\n");
        await test.Shell.OpenDocumentAsync(readme);
        var preview = test.Shell.ActiveDocument!.MarkdownPreview!;
        preview.Desktop = test.Desktop;

        preview.OpenLink("https://example.com/a");
        preview.OpenLink("mailto:someone@example.com");
        preview.OpenLink("missing.md");
        preview.OpenLink("docs/guide.md#start");

        Assert.Equal(["https://example.com/a"], test.Desktop.Opened);
        await UntilAsync(() => test.Shell.Documents.Any(document => string.Equals(Path.GetFullPath(document.State.Path), guide, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(2, test.Shell.Documents.Count);
        Assert.Null(preview.ImagePath("https://example.com/logo.png"));
        Assert.Null(preview.ImagePath("docs/guide.md"));
    });

    [Fact]
    public Task ALargeFileIsNotParsedWhileTyping() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var path = await test.CreateFileAsync("BIG.md", "# Big\n\n" + string.Concat(Enumerable.Repeat("A paragraph of filler text.\n\n", 12_000)));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        var preview = editor.MarkdownPreview!;
        preview.CycleCommand.Execute(null);
        await UntilAsync(() => preview.Document.Blocks.Count > 0);
        Assert.False(preview.IsLive);
        var shown = preview.Document;

        editor.State.Content = "# Small now\n";
        await preview.RefreshCommand.ExecuteAsync(null);

        Assert.NotSame(shown, preview.Document);
        Assert.Single(preview.Document.Blocks);
        Assert.True(preview.IsLive);
    });
}
