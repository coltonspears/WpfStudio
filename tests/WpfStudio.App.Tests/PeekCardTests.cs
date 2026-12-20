using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

/// <summary>The Peek Definition card keeps showing its model after its popup closes and opens again, as scrolling its line away and back does.</summary>
public sealed class PeekCardTests
{
    [Fact]
    public async Task ACardShownAgainFollowsTheDefinitionChosenInIt()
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
        }) { IsBackground = true, Name = "Peek card test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(1));
    }

    private static async Task VerifyAsync()
    {
        var texts = new Dictionary<string, string> { [@"C:\Code\A.cs"] = "class A\n{\n}\n", [@"C:\Code\B.cs"] = "class B\n{\n}\n" };
        var model = new PeekViewModel(0, "Thing", [new(@"C:\Code\A.cs", 1, 7, "Definition"), new(@"C:\Code\B.cs", 1, 7, "Definition")],
            (path, _) => Task.FromResult<string?>(texts[path]), _ => Task.CompletedTask);
        var host = new Grid();
        var window = new Window { Content = host, Width = 600, Height = 500, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            var card = new PeekCard(new TextEditor(), model, 560);
            host.Children.Add(card);
            await Idle();
            Assert.Contains(TextsIn(card), text => text.StartsWith("A.cs", StringComparison.Ordinal));

            // Closing the popup takes the card out of the window; opening it puts the same card back.
            host.Children.Remove(card);
            await Idle();
            host.Children.Add(card);
            await Idle();

            model.Selected = model.Targets[1];
            await Idle();
            Assert.Contains(TextsIn(card), text => text.StartsWith("B.cs", StringComparison.Ordinal));
            Assert.DoesNotContain(TextsIn(card), text => text.StartsWith("A.cs", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    }

    private static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static IEnumerable<string> TextsIn(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is TextBlock { Text: { } text }) yield return text;
            foreach (var nested in TextsIn(child)) yield return nested;
        }
    }
}
