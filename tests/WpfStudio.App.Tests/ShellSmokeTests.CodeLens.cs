using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// A file is drawn once with its text and again when the counts and Git history arrive. Every line has to be in the same place
    /// both times, with a real worker and repository behind the rows, and stay there while a declaration is typed over.
    /// </summary>
    private async Task VerifyLensRowsKeepTheirPlaceAsync(string root, MainWindow window, ShellViewModel shell)
    {
        await LoadSettledWorkspaceAsync(shell, Path.Combine(root, "samples/CounterApp/CounterApp.csproj"));
        await shell.OpenDocumentAsync(Path.Combine(root, "samples/CounterApp/CounterViewModel.cs"));
        var document = shell.ActiveDocument!;
        EditorSurface? editor = null;
        var opened = Stopwatch.StartNew();
        while (editor is not { TextArea.TextView.VisualLinesValid: true })
        {
            Assert.True(opened.Elapsed < TimeSpan.FromSeconds(30), "The file was not drawn.");
            await Idle();
            editor = Descendants<EditorSurface>(window).FirstOrDefault(item => ReferenceEquals(item.ViewModel, document));
        }
        var view = editor.TextArea.TextView;
        Dictionary<int, (double Top, double Left)> Places() => view.VisualLines.ToDictionary(line => line.FirstDocumentLine.LineNumber,
            line => (line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop), view.TranslatePoint(default, editor).X));
        Assert.True(document.CodeLensVersion < 0, "The counts arrived before the file was drawn, so this says nothing.");
        var first = Places();
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/codelens-reserved.png"));
        bool Shows(string text) => Descendants<TextBlock>(view).Any(block => block.Text.Contains(text, StringComparison.Ordinal));
        Assert.False(Shows("reference"));

        await UntilAsync(() => document.CodeLensVersion == document.State.Version && document.BlameVersion == document.State.Version, "the counts and the Git history");
        await Idle();
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/codelens-counted.png"));
        Assert.True(Shows("reference") && Shows(" ago"), "The rows have their text.");
        var last = Places();
        Assert.True(first.Count > 10);
        Assert.Equal(first.OrderBy(line => line.Key), last.OrderBy(line => line.Key));
        output.WriteLine($"{first.Count} lines stayed in place while {document.CodeLenses.Count} rows got their text.");

        // Typed over, a declaration keeps its row in every drawing, until the counts for the new text are in and after.
        int drawings = 0;
        var moved = new List<string>();
        void Compare(object? sender, EventArgs args)
        {
            drawings++;
            foreach (var (line, (top, _)) in Places())
                if (last.TryGetValue(line, out var before) && before.Top != top) moved.Add($"Drawing {drawings}: line {line} went from {before.Top} to {top}.");
        }
        view.VisualLinesChanged += Compare;
        foreach (var (old, typed) in new[] { ("Increment()", "Advance"), ("private void", "internal") })
        {
            editor.Select(editor.Text.IndexOf(old, StringComparison.Ordinal), old.TrimEnd('(', ')').Split(' ')[0].Length);
            foreach (var character in typed)
            {
                editor.TextArea.PerformTextInput(character.ToString());
                await Idle();
            }
        }
        Assert.Contains("internal void Advance()", document.State.Content, StringComparison.Ordinal);
        Assert.True(document.CodeLensVersion != document.State.Version, "The counts arrived while typing, so this says less.");
        await UntilAsync(() => document.CodeLensVersion == document.State.Version && document.BlameVersion == document.State.Version, "the counts after typing");
        await Idle();
        view.VisualLinesChanged -= Compare;
        Assert.Contains(document.CodeLenses, lens => lens.Name == "Advance");
        Assert.True(moved.Count == 0, string.Join(Environment.NewLine, moved.Take(5)));
        output.WriteLine($"They stayed in place through {drawings} drawings while a name and a modifier were typed over.");
        await shell.CloseDocumentAsync(document, discardChanges: true);
    }

    /// <summary>
    /// Lenses are requested, clicked and interrupted against a real worker and real bound collections. A fault in a
    /// background lens request must not reach the finalizer thread, and nothing may touch UI state off the UI thread.
    /// </summary>
    private async Task VerifyCodeLensThreadingAsync(string root, ShellViewModel shell, WorkspaceClient workspace)
    {
        var violations = new ConcurrentQueue<string>();
        var unobserved = new ConcurrentQueue<string>();
        void FirstChance(object? sender, FirstChanceExceptionEventArgs args)
        {
            if (args.Exception is NotSupportedException or InvalidOperationException
                && (args.Exception.Message.Contains("Dispatcher thread", StringComparison.Ordinal)
                    || args.Exception.Message.Contains("different thread owns", StringComparison.Ordinal)
                    || args.Exception.Message.Contains("invalid thread", StringComparison.Ordinal)))
                violations.Enqueue(args.Exception.Message + Environment.NewLine + Environment.StackTrace);
        }
        void Unobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            args.SetObserved();
            unobserved.Enqueue(args.Exception.ToString());
        }
        // Why UnhandledFaultReporter marshals: on the finalizer thread this read would throw, and that exception ends the process.
        var offThread = await Task.Run(() => Record.Exception(() => Application.Current.MainWindow));
        Assert.Contains("different thread owns", Assert.IsType<InvalidOperationException>(offThread).Message);

        AppDomain.CurrentDomain.FirstChanceException += FirstChance;
        TaskScheduler.UnobservedTaskException += Unobserved;
        try
        {
            await shell.LoadWorkspaceAsync(Path.Combine(root, "samples/CounterApp/CounterApp.csproj"));
            await shell.OpenDocumentAsync(Path.Combine(root, "samples/CounterApp/CounterViewModel.cs"));
            await Idle();
            var document = shell.ActiveDocument!;
            await UntilAsync(() => document.CodeLenses.Count > 0, "the first lenses");

            // Clicking a count publishes references into the bound search results.
            var lens = document.CodeLenses[0];
            document.RequestCodeLens(lens, lens.Position);
            await UntilAsync(() => shell.SearchResults.Count > 0 || shell.Status.Contains("symbol reference", StringComparison.Ordinal), "the clicked lens's references");

            // Switching tabs, toggling the rows and closing an editor while a request runs.
            await shell.OpenDocumentAsync(Path.Combine(root, "samples/CounterApp/MainWindow.xaml.cs"));
            await Idle();
            var other = shell.ActiveDocument!;
            await Task.Delay(400);
            shell.ActiveDocument = document;
            shell.ShowCodeLens = false;
            await Idle();
            shell.ShowCodeLens = true;
            await Idle();
            shell.ShowInlineBlame = !shell.ShowInlineBlame;
            await Idle();
            shell.ShowInlineBlame = !shell.ShowInlineBlame;
            await Idle();
            await shell.CloseDocumentAsync(other, discardChanges: true);
            await Idle();

            // Typing while a request runs, then losing the worker while another waits to start, both fault the request.
            var original = document.State.Content;
            for (var edit = 0; edit < 4; edit++)
            {
                document.State.Content += "\n// typing";
                await Task.Delay(1900);
            }
            document.State.Content = original + "\n// worker exits";
            await Task.Delay(500);
            if (workspace.WorkerProcessId is { } worker) Process.GetProcessById(worker).Kill();
            await Task.Delay(3000);

            for (var pass = 0; pass < 3; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Idle();
            }
            output.WriteLine($"Thread violations: {violations.Count}; unobserved faults: {unobserved.Count}");
            foreach (var item in violations.Take(5)) output.WriteLine(item);
            foreach (var item in unobserved.Take(5)) output.WriteLine(item);
            Assert.Empty(violations);
            Assert.Empty(unobserved);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
            TaskScheduler.UnobservedTaskException -= Unobserved;
        }
    }

    private static async Task UntilAsync(Func<bool> condition, string description)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(90), "Timed out waiting for " + description);
            await Task.Delay(50);
        }
    }
}
