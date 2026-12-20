using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>Sticky scroll in a real editor in a window: what is pinned as the view scrolls, and where a pinned line leads.</summary>
public sealed class StickyScrollStripTests
{
    [Fact]
    public async Task TheHeadersAboveTheViewArePinnedAndLeadBackToTheirLine()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await VerifyAsync();
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Sticky scroll test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(1));
    }

    private static async Task VerifyAsync()
    {
        // Line 1 opens the namespace, 3 the class; each method takes eight lines from line 5: its header, then an if block at +2.
        var lines = new List<string> { "namespace Demo", "{", "    public class Big", "    {" };
        for (int i = 0; i < 30; i++) lines.AddRange([$"        public void M{i}()", "        {", "            if (i > 0)", "            {", "                Run();", "            }", "        }", ""]);
        lines.AddRange(["    }", "}"]);
        string text = string.Join("\n", lines);
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Sticky.cs"), text);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { });
        var editor = new EditorSurface { ViewModel = model };
        var window = new Window { Content = editor, Width = 700, Height = 400, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            await UntilAsync(() => editor.IsLoaded && editor.TextArea.TextView.VisualLinesValid, "the editor to load");
            var view = editor.TextArea.TextView;
            var strip = editor.StickyScroll!;
            Assert.Equal(0, strip.PinnedCount);
            Assert.Equal(Visibility.Collapsed, strip.Visibility);

            // With line 8 at the top: the namespace, the class and M0, whose last line, 11, is right under its row.
            editor.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(8));
            await UntilAsync(() => strip.PinnedCount == 3, "three lines to be pinned");
            Assert.Equal([1, 3, 5], Enumerable.Range(0, strip.PinnedCount).Select(strip.PinnedLine));
            Assert.Equal(Visibility.Visible, strip.Visibility);

            // The wheel over a pinned line scrolls the text, as the input system sends it: the preview down to the strip, then the
            // wheel up from it, sharing whether it was handled. The preview passes the editor, where Ctrl+wheel zooms.
            int previews = 0;
            MouseWheelEventHandler seen = (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, strip)) previews++;
            };
            editor.PreviewMouseWheel += seen;
            double before = view.VerticalOffset;
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            strip.RaiseEvent(preview);
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, preview.Timestamp, -120) { RoutedEvent = UIElement.MouseWheelEvent, Handled = preview.Handled };
            strip.RaiseEvent(wheel);
            editor.PreviewMouseWheel -= seen;
            Assert.Equal(1, previews);
            Assert.True(wheel.Handled, "Something on the editor's route should have taken the wheel.");
            await UntilAsync(() => view.VerticalOffset > before, "the wheel over the strip to scroll the text");

            // Further down, with M3's if block open under the strip's fourth row: four lines.
            editor.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(5 + 3 * 8 + 1));
            await UntilAsync(() => strip.PinnedCount == 4, "four lines to be pinned");
            Assert.Equal([1, 3, 5 + 3 * 8, 7 + 3 * 8], Enumerable.Range(0, strip.PinnedCount).Select(strip.PinnedLine));

            // A pinned line leads to its header, which then shows where it was pinned, under the lines still pinned above it.
            strip.GoTo(2, 5 + 3 * 8);
            await UntilAsync(() => strip.PinnedCount == 2, "the strip to follow");
            Assert.Equal(text.IndexOf("public void M3()", StringComparison.Ordinal), editor.CaretOffset);
            Assert.Equal(view.GetVisualTopByDocumentLine(5 + 3 * 8) - 2 * view.DefaultLineHeight, view.VerticalOffset, 3);

            // Typing changes the scopes once it pauses: a new method above M3 moves its header down.
            editor.Document.Insert(state.Content.IndexOf("        public void M3()", StringComparison.Ordinal), "        void Added()\n        {\n        }\n");
            editor.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(5 + 3 * 8 + 3 + 1));
            await UntilAsync(() => strip.PinnedCount == 4 && strip.PinnedLine(2) == 5 + 3 * 8 + 3, "the scopes to be read again");

            // Back at the top nothing is pinned or drawn.
            editor.ScrollToVerticalOffset(0);
            await UntilAsync(() => strip.PinnedCount == 0, "the strip to empty");
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Waited for " + what + ".");
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(10);
        }
    }
}
