using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AvalonDock;
using AvalonDock.Layout;
using ICSharpCode.AvalonEdit.Folding;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.ViewModels;
using WpfStudio.Core;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>Files that are more than text: Markdown as a page, comma-separated values as a table, images, and a solution file in its colours.</summary>
    private static async Task VerifyFileTypesAsync(string root, string data, MainWindow window, DockingManager manager, ShellViewModel shell)
    {
        string shots = Path.Combine(root, "artifacts/screenshots"), folder = Path.Combine(data, "files");
        string page = Path.Combine(folder, "README.md"), table = Path.Combine(folder, "people.csv"), picture = Path.Combine(folder, "logo.png"), solution = Path.Combine(folder, "Shop.sln");
        Directory.CreateDirectory(folder);
        var sections = string.Join("\n\n", Enumerable.Range(1, 40).Select(index => $"## Section {index}\n\nSome text about number {index}, long enough to be a paragraph."));
        await File.WriteAllTextAsync(page, $"# Shop\n\n[Down](#section-30) ![Logo](logo.png)\n\n```csharp\nvar total = 1;\t// Cents\n```\n\n| Name | Price |\n|---|--:|\n| Tea | 3 |\n\n{sections}\n");
        await File.WriteAllTextAsync(table, "Id,Name\n" + string.Concat(Enumerable.Range(1, 500).Select(index => $"{index},Person {index}\n")));
        await File.WriteAllTextAsync(solution, "Microsoft Visual Studio Solution File, Format Version 12.00\nGlobal\n\tGlobalSection(SolutionProperties) = preSolution\n\t\tHideSolutionNode = FALSE\n\tEndGlobalSection\nEndGlobal\n");
        WritePicture(picture, 64, 48);
        await shell.CloseAllDocumentsCommand.ExecuteAsync(null);

        // --- A page beside its text.
        await shell.OpenDocumentAsync(page);
        var document = shell.ActiveDocument!;
        var preview = document.Preview!;
        preview.Choice = DocumentLayout.Split;
        await UntilAsync(() => Views<MarkdownView>().Length == 1 && Page().Blocks.Count == preview.Markdown?.Blocks.Count, "the page");
        var editor = Descendants<EditorSurface>(window).Single(item => ReferenceEquals(item.ViewModel, document));
        Assert.True(editor.IsVisible);
        await UntilAsync(() => Descendants<Image>(Views<MarkdownView>()[0]).Any(image => image.Source is not null), "the picture on the page");
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "markdown-split.png"));

        // An edit builds the block it is in again, and leaves the others as they are.
        var before = Page().Blocks.ToArray();
        editor.Document.Insert(editor.Document.GetLineByNumber(1).EndOffset, " and more");
        await UntilAsync(() => Title() == "Shop and more", "the edited heading");
        Assert.NotSame(before[0], Page().Blocks.FirstBlock);
        Assert.Equal(before.Skip(1), Page().Blocks.Skip(1));
        Assert.Contains(Descendants<TextBlock>(Views<MarkdownView>()[0]), text => new TextRange(text.ContentStart, text.ContentEnd).Text == "var total = 1;  // Cents");

        // A picture that could not be read is tried again with its paragraph, although its file has the same time as before.
        var locked = Path.Combine(folder, "locked.png");
        WritePicture(locked, 32, 32);
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            editor.Document.Insert(editor.Document.GetLineByNumber(3).EndOffset, " ![Locked](locked.png)");
            await UntilAsync(() => TextOf(1).Contains("[Locked]", StringComparison.Ordinal), "the name of the locked picture");
        }
        editor.Document.Insert(editor.Document.GetLineByNumber(3).EndOffset, " again");
        await UntilAsync(() => TextOf(1).Contains("again", StringComparison.Ordinal) && Descendants<Image>(Views<MarkdownView>()[0]).Count(image => image.Source is not null) == 2, "the picture that was locked");

        // The page goes where the editor goes, and the editor where the page is double-clicked.
        // Step by step it never leaps ahead: the end used to come all at once.
        double last = 0, longest = 0, step = (editor.ExtentHeight - editor.ViewportHeight) / 40;
        for (var index = 1; index <= 40; index++)
        {
            editor.ScrollToVerticalOffset(index * step);
            await Idle();
            longest = Math.Max(longest, Math.Abs(Scroller().VerticalOffset - last));
            last = Scroller().VerticalOffset;
        }
        Assert.True(longest < Scroller().ScrollableHeight / 40 * 3, $"The page moved {longest:N0} of its {Scroller().ScrollableHeight:N0} at once");
        Assert.True(last > Scroller().ScrollableHeight - 80, $"The page stopped at {last:N0} of {Scroller().ScrollableHeight:N0}");
        editor.ScrollToHome();
        await UntilAsync(() => Scroller().VerticalOffset == 0, "the top of the page");
        Views<MarkdownView>()[0].ShowSourceAt(Page().Blocks.ElementAt(3).ContentStart.GetCharacterRect(LogicalDirection.Forward).Top + 2);
        await Idle();
        Assert.Equal("| Name | Price |", editor.Document.GetText(editor.Document.GetLineByOffset(editor.CaretOffset)));

        // --- The page alone: links lead to their headings, and its key brings the text back.
        preview.Choice = DocumentLayout.Preview;
        await UntilAsync(() => !editor.IsVisible, "the page without its text");
        preview.Follow("#section-30");
        await Idle();
        var offset = Scroller().VerticalOffset;
        Assert.True(offset > 400, $"The page is scrolled to {offset:N0}");
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "markdown-page.png"));

        // --- A table, in the same place on the screen.
        await shell.OpenDocumentAsync(table);
        shell.ActiveDocument!.Preview!.Choice = DocumentLayout.Preview;
        await UntilAsync(() => Views<TableView>().Length == 1 && Grid().Items.Count == 500, "the table");
        Assert.Equal(["", "Id", "Name"], Grid().Columns.Select(column => column.Header));
        Assert.Contains(Descendants<TextBlock>(Grid()), text => text.Text == "Person 3");
        shell.ActiveDocument.Preview.HasHeader = false;
        await Idle();
        Assert.Equal(["", "Column 1", "Column 2"], Grid().Columns.Select(column => column.Header));
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "csv-table.png"));

        // The page is where it was left, although its view showed nothing meanwhile.
        shell.ActiveDocument = document;
        await UntilAsync(() => Views<MarkdownView>().Length == 1 && Math.Abs(Scroller().VerticalOffset - offset) < 2, "the page where it was left");
        var key = Descendants<FrameworkElement>(window).Where(element => ReferenceEquals(element.DataContext, document)).SelectMany(element => element.InputBindings.OfType<KeyBinding>())
            .Single(binding => binding.Key == Key.V && binding.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Same(preview.ToggleCommand, key.Command);
        key.Command.Execute(null);
        await UntilAsync(() => Descendants<EditorSurface>(window).Any(item => item.IsVisible && ReferenceEquals(item.ViewModel, document)), "the text alone");
        Assert.Empty(Views<MarkdownView>());

        // --- An image has a tab of its own, which follows the file and closes like any other.
        await shell.OpenDocumentAsync(picture);
        await UntilAsync(() => Views<ImageDocumentView>().Length == 1 && Shown()?.PixelWidth == 64, "the image");
        Assert.Contains(manager.Layout.Descendents().OfType<LayoutDocument>(), tab => tab.ContentId == picture && tab.IsActive);
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "image.png"));
        await shell.TogglePinTabCommand.ExecuteAsync(null);
        await UntilAsync(() => FirstTab() == picture, "the pinned image before the other tabs");
        await shell.TogglePinTabCommand.ExecuteAsync(null);
        WritePicture(picture, 96, 32);
        await UntilAsync(() => Shown()?.PixelWidth == 96, "the image after its file changed");
        manager.Layout.Descendents().OfType<LayoutDocument>().Single(tab => tab.ContentId == picture).Close();
        await UntilAsync(() => shell.Images.Items.Count == 0 && ReferenceEquals(shell.ActiveDocument, document), "the file before the image");

        // --- A solution file is neither XML nor C#, and has colours and folding all the same.
        await shell.OpenDocumentAsync(solution);
        await UntilAsync(() => Descendants<EditorSurface>(window).Any(item => item.IsVisible && item.SyntaxHighlighting?.Name == "Solution"), "the solution's colours");
        var solutionEditor = Descendants<EditorSurface>(window).Single(item => ReferenceEquals(item.ViewModel, shell.ActiveDocument));
        Assert.Equal(2, Assert.IsAssignableFrom<FoldingManager>(solutionEditor.TextArea.TextView.GetService(typeof(FoldingManager))).AllFoldings.Count());
        shell.ActiveDocument = document;
        await shell.SaveCommand.ExecuteAsync(null);
        await shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        await Idle();
        Assert.True(shell.OpenTabs.Count == 0, string.Join("; ", shell.Documents.Select(item => $"{item.State.Name} dirty={item.State.IsDirty}")) + " / " + shell.Status);

        // --- A solution's tabs come back when it opens again: the image among the others and in front, as it was left.
        var sample = Path.Combine(root, "samples/CounterApp/CounterApp.csproj");
        await LoadSettledWorkspaceAsync(shell, sample);
        await shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        foreach (var path in new[] { solution, picture, table }) await shell.OpenDocumentAsync(path);
        shell.Images.Active = shell.Images.Find(picture);
        await LoadSettledWorkspaceAsync(shell, sample);
        Assert.Equal([solution, picture, table], shell.OpenTabs.Select(tab => tab.ContentId));
        // The dock has the same tabs. Their order there is not checked: it moves a selected tab that does not fit to the front, and the
        // tool panes of the steps before this one can fill the strip.
        await UntilAsync(() => Tabs().Order().SequenceEqual(new[] { solution, picture, table }.Order()) && manager.ActiveContent is ImageDocumentViewModel front && front.FilePath == picture && Views<ImageDocumentView>().Length == 1 && Shown()?.PixelWidth == 96,
            "the solution's tabs with the image in front");
        // The table is still a table: putting its caret back did not ask for its text.
        Assert.Equal(DocumentLayout.Preview, shell.Documents.Single(item => item.State.Path == table).Preview!.Mode);
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "session-image.png"));
        await shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        await Idle();
        Assert.Empty(shell.OpenTabs);

        T[] Views<T>() where T : FrameworkElement => [.. Descendants<T>(window).Where(view => view.IsVisible)];
        FlowDocument Page() => Descendants<FlowDocumentScrollViewer>(Views<MarkdownView>().Single()).First().Document;
        string Title() => TextOf(0);
        string TextOf(int index)
        {
            var block = Page().Blocks.ElementAt(index);
            return new TextRange(block.ContentStart, block.ContentEnd).Text.Trim();
        }
        ScrollViewer Scroller() => Descendants<ScrollViewer>(Views<MarkdownView>().Single()).First();
        DataGrid Grid() => Descendants<DataGrid>(Views<TableView>().Single()).Single();
        string[] Tabs() => [.. manager.Layout.Descendents().OfType<LayoutDocument>().Select(tab => tab.ContentId).Where(File.Exists)];
        string FirstTab() => manager.Layout.Descendents().OfType<LayoutDocument>().Single(tab => tab.ContentId == picture).Parent.Children.OfType<LayoutDocument>().First().ContentId;
        BitmapSource? Shown() => Descendants<Image>(Views<ImageDocumentView>().Single()).Select(image => image.Source).OfType<BitmapSource>().FirstOrDefault();
    }

    private static void WritePicture(string path, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4) (pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]) = (240, 140, 90, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
