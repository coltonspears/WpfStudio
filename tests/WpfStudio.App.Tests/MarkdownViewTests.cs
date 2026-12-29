using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Tests;

/// <summary>A long page is built in steps. Whatever happens before it is complete, it ends as the text says.</summary>
public sealed class MarkdownViewTests
{
    private const int Paragraphs = 400;
    private static readonly string Long = string.Join("\n\n", Enumerable.Range(1, Paragraphs).Select(number => $"Paragraph {number} with **some** text in it."));

    [Fact]
    public Task ALongPageComesInStepsAndCompletesByItself() => ShowAsync(Long, async (view, _, _) =>
    {
        await EditorTest.UntilAsync(() => Texts(view).Count > 0);
        Assert.InRange(Texts(view).Count, 1, Paragraphs - 1);

        await EditorTest.UntilAsync(() => Texts(view).Count == Paragraphs);
        Assert.Equal($"Paragraph {Paragraphs} with some text in it.", Texts(view)[^1]);
    });

    [Fact]
    public Task AnEditWhileThePageIsBuiltIsOnIt() => ShowAsync(Long, async (view, state, _) =>
    {
        await EditorTest.UntilAsync(() => Texts(view).Count > 0);

        state.Content = Long.Replace("Paragraph 2 ", "Changed 2 ", StringComparison.Ordinal).Replace("Paragraph 399 ", "Changed 399 ", StringComparison.Ordinal);

        await EditorTest.UntilAsync(() => Texts(view) is { Count: Paragraphs } texts && texts[398].StartsWith("Changed 399 ", StringComparison.Ordinal));
        Assert.StartsWith("Changed 2 ", Texts(view)[1], StringComparison.Ordinal);
        Assert.StartsWith("Paragraph 3 ", Texts(view)[2], StringComparison.Ordinal);
    });

    [Fact]
    public Task ThePageIsBackWhereItWasLeft() => ShowAsync(Long, async (view, _, window) =>
    {
        await EditorTest.UntilAsync(() => Texts(view).Count == Paragraphs);
        WpfTest.Settle();
        Scroller(view).ScrollToVerticalOffset(3000);
        await EditorTest.UntilAsync(() => Scroller(view).VerticalOffset == 3000);

        window.Content = null;
        WpfTest.Settle();
        Assert.Empty(Texts(view));
        window.Content = view;

        await EditorTest.UntilAsync(() => Texts(view).Count == Paragraphs && Math.Abs(Scroller(view).VerticalOffset - 3000) < 2);
        await EditorTest.UntilAsync(() => Viewer(view).Opacity == 1);
    });

    private static Task ShowAsync(string text, Func<MarkdownView, DocumentState, Window, Task> verify) => WpfTest.RunAsync(async () =>
    {
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Long.md"), text);
        var preferences = new EditorPreferences(new FontCatalog()) { MarkdownLayout = DocumentLayout.Preview };
        using var preview = DocumentPreviewViewModel.For(state, preferences, new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { })!;
        var view = new MarkdownView { DataContext = preview };
        var window = new Window { Content = view, Width = 600, Height = 400, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            await verify(view, state, window);
        }
        finally
        {
            window.Close();
        }
    });

    private static FlowDocumentScrollViewer Viewer(MarkdownView view) => (FlowDocumentScrollViewer)view.FindName("Viewer");

    private static List<string> Texts(MarkdownView view) => [.. Viewer(view).Document.Blocks.Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text)];

    private static ScrollViewer Scroller(DependencyObject element)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            if (child is ScrollViewer scroller) return scroller;
            if (Scroller(child) is { } found) return found;
        }
        return null!;
    }
}
