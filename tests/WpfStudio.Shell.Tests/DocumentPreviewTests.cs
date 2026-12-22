using System.Text;
using System.Windows.Controls;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Markdown;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

public sealed class DocumentPreviewTests
{
    [Fact]
    public async Task MarkdownIsReadWithItsUnsavedEdits()
    {
        using var test = new Preview("a.md", "# One");
        Assert.Equal((PreviewKind.Markdown, DocumentLayout.Split), (test.Model.Kind, test.Model.Mode));
        await UntilAsync(() => test.Model.Markdown is not null);
        Assert.Equal(["one"], Anchors(test.Model));

        test.State.Content = "# One\n\n## Two";
        await UntilAsync(() => test.Model.Markdown!.Blocks.Count == 2);
        Assert.Equal(["one", "two"], Anchors(test.Model));
        Assert.False(test.Model.IsEmpty);
        test.State.Content = "";
        await UntilAsync(() => test.Model.IsEmpty);
    }

    [Fact]
    public async Task AFileWithoutAPreviewHasNone()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("A.cs", "class A { }"));
        Assert.Null(test.Shell.ActiveDocument!.Preview);
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("a.csv", "a,b"));
        Assert.Equal(PreviewKind.Table, test.Shell.ActiveDocument!.Preview!.Kind);
    }

    [Fact]
    public async Task NothingIsReadWhileOnlyTheSourceIsShown()
    {
        using var test = new Preview("a.md", "# One", preferences => preferences.MarkdownLayout = DocumentLayout.Source);
        Assert.False(test.Model.ShowsPreview);
        test.State.Content = "# Two";
        await Task.Delay(400);
        Assert.Null(test.Model.Markdown);

        test.Model.Choice = DocumentLayout.Split;
        await UntilAsync(() => test.Model.Markdown is not null);
        Assert.Equal(["two"], Anchors(test.Model));
    }

    [Fact]
    public void TheChosenLayoutIsRememberedForFilesOfItsKind()
    {
        using var first = new Preview("a.md", "# One");
        first.Model.Choice = DocumentLayout.Preview;
        Assert.Equal((DocumentLayout.Preview, DocumentLayout.Preview), (first.Model.Mode, first.Preferences.MarkdownLayout));
        // Going to a line needs the text, which says nothing about how the user likes to read.
        first.Model.RevealSource();
        Assert.Equal((DocumentLayout.Split, DocumentLayout.Preview), (first.Model.Mode, first.Preferences.MarkdownLayout));
        first.Model.Choice = DocumentLayout.Source;
        first.Model.RevealSource();
        Assert.Equal(DocumentLayout.Source, first.Model.Mode);

        first.Model.ToggleCommand.Execute(null);
        Assert.Equal((DocumentLayout.Preview, DocumentLayout.Preview), (first.Model.Choice, first.Preferences.MarkdownLayout));
        first.Model.ToggleCommand.Execute(null);
        Assert.Equal((DocumentLayout.Source, DocumentLayout.Source), (first.Model.Choice, first.Preferences.MarkdownLayout));
        Assert.Equal(DocumentLayout.Preview, first.Preferences.TableLayout);
    }

    [Fact]
    public async Task ATableHasColumnsNamedByItsFirstRowUntilToldOtherwise()
    {
        using var test = new Preview("a.csv", "Id,Name\n1,Ada\n2,Grace\n");
        Assert.Equal(DocumentLayout.Preview, test.Model.Mode);
        await UntilAsync(() => test.Model.Table is not null);
        Assert.True(test.Model.HasHeader);
        Assert.Equal(["Id", "Name"], test.Model.Table!.Columns.Select(column => column.Name));
        Assert.Equal([true, false], test.Model.Table.Columns.Select(column => column.IsNumeric));
        Assert.Equal("2 rows × 2 columns", test.Model.Details);

        test.Model.HasHeader = false;
        Assert.Equal(["Column 1", "Column 2"], test.Model.Table.Columns.Select(column => column.Name));
        Assert.Equal(3, test.Model.Table.Rows.Count);

        // The choice holds while the file is edited, whatever the next guess would be.
        test.State.Content = "Id,Name\n1,Ada\n";
        await UntilAsync(() => test.Model.Table.Rows.Count == 2);
        Assert.False(test.Model.HasHeader);
    }

    [Fact]
    public async Task ATableSaysWhatIsWrongWithIt()
    {
        using var test = new Preview("a.csv", "a;b\n1;2\n3;\"never closed\n4;5\n");
        await UntilAsync(() => test.Model.Table is not null);
        Assert.Contains("separated by semicolons", test.Model.Details, StringComparison.Ordinal);
        Assert.Contains("starts on line 3", test.Model.Note, StringComparison.Ordinal);
        test.State.Content = string.Join(',', Enumerable.Range(0, 300)) + "\n";
        await UntilAsync(() => test.Model.Note.Contains("200 columns", StringComparison.Ordinal));
        Assert.Equal(TableContent.MaximumColumns, test.Model.Table!.Columns.Count);
    }

    [Fact]
    public async Task ATabSeparatedFileIsNeverGuessedToBeSomethingElse()
    {
        using var test = new Preview("a.tsv", "a,b\tc\n1,2\t3\n");
        await UntilAsync(() => test.Model.Table is not null);
        Assert.Equal(["a,b", "c"], test.Model.Table!.Columns.Select(column => column.Name));
    }

    [Fact]
    public async Task AVeryLongPageIsCutAndSaysSo()
    {
        using var test = new Preview("a.md", string.Concat(Enumerable.Repeat("text\n\n", DocumentPreviewViewModel.MaximumPieces * 2)));
        await UntilAsync(() => test.Model.Markdown is not null);
        Assert.InRange(test.Model.Markdown!.Blocks.Count, 1, DocumentPreviewViewModel.MaximumPieces);
        Assert.Contains("too long", test.Model.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinksLeadToFilesAddressesAndHeadings()
    {
        await using var test = new ShellTestContext();
        string readme = await test.CreateFileAsync("README.md", "# Read me"), guide = await test.CreateFileAsync("docs/user guide.md", "# Guide");
        await test.Shell.OpenDocumentAsync(readme);
        var preview = test.Shell.ActiveDocument!.Preview!;
        List<string> anchors = [];
        preview.AnchorRequested += anchors.Add;

        preview.Follow("#Read-Me");
        preview.Follow("README.md#usage");
        Assert.Equal(["read-me", "usage"], anchors);
        preview.Follow("https://example.com/a?b=c");
        Assert.Equal(["https://example.com/a?b=c"], test.Desktop.Opened);
        preview.Follow("javascript:alert(1)");
        preview.Follow("docs/missing.md");
        Assert.Contains("does not exist", test.Shell.Status, StringComparison.Ordinal);
        Assert.Single(test.Desktop.Opened);
        Assert.Same(preview, test.Shell.ActiveDocument!.Preview);

        preview.Follow("docs/user%20guide.md#start");
        await UntilAsync(() => test.Shell.ActiveDocument?.State.Path == Path.GetFullPath(guide));
    }

    [Fact]
    public async Task GoingToALineBringsTheTextBack()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("a.csv", "a,b\n1,2\n3,4\n"));
        var editor = test.Shell.ActiveDocument!;
        Assert.Equal(DocumentLayout.Preview, editor.Preview!.Mode);
        editor.Preview.ShowLine(3);
        Assert.Equal(DocumentLayout.Split, editor.Preview.Mode);
        Assert.Equal(DocumentLayout.Preview, test.Shell.Editor.TableLayout);
    }

    [Fact]
    public async Task ATableThatIsReopenedOrRenamedIsStillATable()
    {
        await using var test = new ShellTestContext();
        string path = Path.GetFullPath(await test.CreateFileAsync("people.csv", "Id,Name\n1,Ann\n")), moved = Path.Combine(test.Root, "staff.csv");
        await test.Shell.OpenDocumentAsync(path);
        test.Shell.ActiveDocument!.State.CaretOffset = 8;
        await test.Shell.CloseDocumentAsync(test.Shell.ActiveDocument);

        await test.Shell.ReopenClosedTabCommand.ExecuteAsync(null);
        Assert.Equal((DocumentLayout.Preview, 8), (test.Shell.ActiveDocument!.Preview!.Mode, test.Shell.ActiveDocument.State.CaretOffset));

        File.Move(path, moved);
        await ((ISolutionExplorerFileHost)test.Shell).FollowMovesAsync([new FileMove(path, moved, false)]);
        Assert.Equal((moved, DocumentLayout.Preview, 8), (test.Shell.ActiveDocument!.State.Path, test.Shell.ActiveDocument.Preview!.Mode, test.Shell.ActiveDocument.State.CaretOffset));
    }

    [Theory]
    [InlineData("guide.md", @"C:\repo\docs\guide.md")]
    [InlineData("../src/A%20B.cs", @"C:\repo\src\A B.cs")]
    [InlineData("guide.md?x#y", @"C:\repo\docs\guide.md")]
    [InlineData("file:///C:/other/a.md", @"C:\other\a.md")]
    [InlineData(@"C:\other\a.md", @"C:\other\a.md")]
    public void ALinkToAFileIsFoundFromTheDocument(string target, string path) =>
        Assert.Equal(new(MarkdownTargetKind.File, path), MarkdownTarget.Resolve(@"C:\repo\docs\index.md", target));

    // Only asking whether such a file exists would sign the user in on a computer of the document's choosing.
    [Theory]
    [InlineData(@"\\evil\share\a.png")]
    [InlineData("file://evil/share/a.png")]
    [InlineData("%5C%5Cevil%5Cshare%5Ca.png")]
    [InlineData(@"\\?\C:\a.png")]
    [InlineData(@"\\.\pipe\a")]
    [InlineData("ms-settings:display")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("")]
    public void ALinkToAnotherComputerOrProgramLeadsNowhere(string target) =>
        Assert.Equal(MarkdownTargetKind.None, MarkdownTarget.Resolve(@"C:\repo\docs\index.md", target).Kind);

    [Fact]
    public void ADocumentOnAShareMayNameItsNeighbours()
    {
        Assert.Equal(new(MarkdownTargetKind.File, @"\\server\share\docs\a.png"), MarkdownTarget.Resolve(@"\\server\share\docs\index.md", "a.png"));
        Assert.Equal(MarkdownTargetKind.None, MarkdownTarget.Resolve(@"\\server\share\docs\index.md", @"\\evil\share\a.png").Kind);
    }

    [Theory]
    [InlineData(new double[] { 50, 60 }, 400, new double[] { 50, 60 })]
    [InlineData(new double[] { 50, 900 }, 400, new double[] { 50, 350 })]
    [InlineData(new double[] { 900, 50, 900 }, 450, new double[] { 200, 50, 200 })]
    [InlineData(new double[] { 900, 900 }, 20, new double[] { 40, 40 })]
    [InlineData(new double[0], 400, new double[0])]
    public void WideColumnsShareWhatNarrowOnesLeave(double[] natural, double available, double[] widths) =>
        Assert.Equal(widths, MarkdownRenderer.FitColumns(natural, available));

    [Theory]
    [InlineData("csharp", "C#")]
    [InlineData("cs", "C#")]
    [InlineData("C#", "C#")]
    [InlineData("xml", "XML")]
    [InlineData("json", "JavaScript")]
    [InlineData("", null)]
    [InlineData("brainfuck", null)]
    public void CodeIsColouredByTheNameAfterItsFence(string language, string? definition) => Assert.Equal(definition, MarkdownRenderer.Definition(language)?.Name);

    [Fact]
    public void TheLayoutsSurviveARestart()
    {
        var preferences = new EditorPreferences(new FontCatalog()) { MarkdownLayout = DocumentLayout.Preview, TableLayout = DocumentLayout.Source };
        var saved = preferences.ToSettings();
        var restored = new EditorPreferences(new FontCatalog());
        Assert.Equal((DocumentLayout.Split, DocumentLayout.Preview), (restored.MarkdownLayout, restored.TableLayout));
        restored.Load(saved);
        Assert.Equal((DocumentLayout.Preview, DocumentLayout.Source), (restored.MarkdownLayout, restored.TableLayout));
        restored.Load(saved with { MarkdownLayout = (DocumentLayout)7 });
        Assert.Equal(DocumentLayout.Split, restored.MarkdownLayout);
    }

    [Fact]
    public async Task TheEditorTheSplitterAndThePreviewShareTheirSpace()
    {
        await RunStaAsync(() =>
        {
            var panel = new SourcePreviewPanel { Children = { new Border(), new Border { Width = 5 }, new Border() } };
            Arrange();
            Assert.Equal([800, 0, 0], Widths());
            panel.Mode = DocumentLayout.Split;
            Arrange();
            Assert.Equal([397.5, 5, 397.5], Widths());

            // As dragging the splitter does.
            panel.ColumnDefinitions[0].Width = new(3, System.Windows.GridUnitType.Star);
            panel.Mode = DocumentLayout.Preview;
            Arrange();
            Assert.Equal([0, 0, 800], Widths());
            panel.Mode = DocumentLayout.Source;
            Arrange();
            Assert.Equal([800, 0, 0], Widths());
            panel.Mode = DocumentLayout.Split;
            Arrange();
            Assert.Equal([596.25, 5, 198.75], Widths());

            void Arrange()
            {
                panel.Measure(new(800, 100));
                panel.Arrange(new(0, 0, 800, 100));
                panel.UpdateLayout();
            }
            double[] Widths() => [.. panel.ColumnDefinitions.Select(column => Math.Round(column.ActualWidth, 2))];
        });
    }

    private static IEnumerable<string> Anchors(DocumentPreviewViewModel preview) => preview.Markdown!.Blocks.OfType<MarkdownHeading>().Select(heading => heading.Anchor);

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 500 && !condition(); attempt++) await Task.Delay(20);
        Assert.True(condition());
    }

    private static Task RunStaAsync(Action test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                test();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private sealed class Preview : IDisposable
    {
        public Preview(string name, string text, Action<EditorPreferences>? configure = null)
        {
            configure?.Invoke(Preferences);
            State = new(Path.Combine(Path.GetTempPath(), name), text, Encoding.UTF8, "");
            Model = DocumentPreviewViewModel.For(State, Preferences, new InlineDispatcher(), Reports.Add)!;
        }

        public EditorPreferences Preferences { get; } = new(new FontCatalog());
        public List<string> Reports { get; } = [];
        public DocumentState State { get; }
        public DocumentPreviewViewModel Model { get; }
        public void Dispose() => Model.Dispose();
    }
}
