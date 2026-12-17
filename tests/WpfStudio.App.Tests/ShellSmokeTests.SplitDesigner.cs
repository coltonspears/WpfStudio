using System.IO;
using System.Windows;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>The sample's main window split with its preview, side by side and stacked, then back to the plain editor.</summary>
    private static async Task VerifySplitDesignerAsync(string root, MainWindow window, ShellViewModel shell)
    {
        await shell.LoadWorkspaceAsync(Path.Combine(root, "samples/CounterApp/CounterApp.csproj"));
        await shell.OpenDocumentAsync(Path.Combine(root, "samples/CounterApp/MainWindow.xaml"));
        await Idle();
        var document = shell.ActiveDocument!;
        Assert.EndsWith("MainWindow.xaml", document.State.Path);
        var split = Assert.IsType<XamlSplitViewModel>(document.Split);
        Assert.True(split.CanSplit);
        var editor = Descendants<EditorSurface>(window).Single(e => ReferenceEquals(e.ViewModel, document));
        var host = Descendants<XamlSplitHost>(window).Single(h => ReferenceEquals(h.Split, split));
        var text = editor.Text;
        editor.CaretOffset = Math.Min(text.Length, 40);
        var caret = editor.CaretOffset;

        if (split.IsSplit) split.IsSplit = false;
        split.Layout = SplitLayout.Default;
        shell.ToggleSplitCommand.Execute(null);
        Assert.True(split.ShowsSplit);
        await Idle();
        var preview = Descendants<XamlSplitPreview>(host).Single();
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            while (!split.HasLiveDesigner || shell.Designer.IsBusy) await Task.Delay(50, deadline.Token);
        await Idle();
        Assert.Same(split, shell.SplitViews.Live);
        Assert.True(preview.ActualWidth > 140 && editor.ActualWidth > 140, $"Preview {preview.ActualWidth} px, editor {editor.ActualWidth} px wide.");
        Assert.Equal(editor.TranslatePoint(new Point(), host).Y, preview.TranslatePoint(new Point(), host).Y, 0);
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/split-designer-side-by-side.png"));

        split.StackedCommand.Execute(null);
        await Idle();
        Assert.True(preview.TranslatePoint(new Point(), host).Y > editor.TranslatePoint(new Point(), host).Y);
        Assert.True(preview.ActualHeight > 100 && editor.ActualHeight > 100);
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/split-designer-stacked.png"));

        // The editor is the same element throughout: its text, caret and view model never left.
        Assert.Same(editor, Descendants<EditorSurface>(window).Single(e => ReferenceEquals(e.ViewModel, document)));
        shell.ToggleSplitCommand.Execute(null);
        await Idle();
        Assert.False(split.IsSplit);
        Assert.Empty(Descendants<XamlSplitPreview>(host));
        Assert.Null(shell.SplitViews.Live);
        Assert.Same(editor, Descendants<EditorSurface>(window).Single(e => ReferenceEquals(e.ViewModel, document)));
        Assert.Equal(text, editor.Text);
        Assert.Equal(caret, editor.CaretOffset);
        Assert.True(Math.Abs(editor.ActualWidth - host.ActualWidth) < 40, "The editor takes the whole tab again.");
        split.Layout = SplitLayout.Default;
        Assert.True(await shell.CloseDocumentAsync(document));
        await Idle();
    }
}
