using System.Diagnostics;
using System.IO;
using System.Reflection;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Performance.Visuals;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// The performance workbench in the real shell, with the real worker: it lists the trace workload fixture, records a round
    /// of its known work, and shows what was recorded in each view. The engine's own tests check the numbers; this checks
    /// that the window, the view model and the worker meet.
    /// </summary>
    private static async Task VerifyPerformanceProfilerAsync(string root, MainWindow window, DockingManager manager, ShellViewModel shell)
    {
        var model = shell.PerformanceProfiler;
        var configuration = typeof(ShellSmokeTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var fixturePath = Path.Combine(root, "tests", "WpfStudio.Profiling.Tests", "Fixtures", "TraceWorkload", "bin", configuration, "net10.0", "WpfStudio.TraceWorkload.dll");
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(fixturePath);
        using var fixture = Process.Start(start)!;
        try
        {
            Assert.StartsWith("READY", await fixture.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)));

            // Showing the workbench for the first time starts the worker and lists what can be recorded.
            shell.ShowToolCommand.Execute("Performance");
            await Idle();
            var tab = manager.Layout.Descendents().OfType<LayoutDocument>().Single(d => d.ContentId == "Performance");
            var pane = Descendants<PerformanceProfilerPane>((System.Windows.DependencyObject)tab.Content).Single();
            Assert.Same(model, pane.DataContext);
            Assert.Equal("Performance", shell.ActiveWorkbench);
            // The focused run gives the docked workbench a desktop-sized document area for review screenshots.
            if (Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_PERFORMANCE_ONLY") == "1")
            {
                window.Width = 1880;
                window.Height = 1120;
                await Idle();
            }
            Assert.True(pane.ActualHeight > 300);
            Assert.False(model.HasTrace);
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-empty.png"));
            await Until(() => model.Processes.Any(p => p.Id == fixture.Id), "The workload was listed as a process that can be recorded");

            model.SelectedProcess = model.Processes.Single(p => p.Id == fixture.Id);
            await model.StartCommand.ExecuteAsync(null);
            Assert.True(model.Recordings.Count == 1, model.Status);
            var recording = model.Recordings[0];
            await Command(fixture, "run");
            // The strip under the toolbar follows the recording once a second.
            await Until(() => recording.Elapsed != "0:00", "The recording reported its progress");
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-recording.png"));
            await model.StopCommand.ExecuteAsync(recording);
            Assert.True(model.HasTrace, model.Status);
            Assert.Empty(model.Recordings);
            // Recording neither pauses the process nor ends it.
            Assert.False(fixture.HasExited);

            // Overview: the headline numbers, and the thread lanes above every view.
            await Until(() => model.Summary is not null && model.Timeline is not null && model.Kpis.Count > 0, "The overview and the timeline loaded");
            Assert.Equal(PerformanceProfilerViewModel.OverviewView, model.SelectedView);
            Assert.True(model.Summary!.SampleCount > 0, model.Status);
            Assert.NotEmpty(model.Threads);
            Assert.True(Descendants<ThreadTimeline>(pane).First(t => t.IsVisible).ActualHeight > 40);
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-overview.png"));

            // Hot spots: the workload spends its CPU time in one method, and the inspector says who calls it.
            model.SelectedView = PerformanceProfilerViewModel.HotSpotsView;
            await Until(() => model.HotSpots.Count > 0, "The hot spots loaded");
            var hash = model.HotSpots.Single(row => row.Method == "WpfStudio.TraceWorkload.Orders.Hash(int)");
            model.SelectedHotSpot = hash;
            await Until(() => model.Method?.Frame.FrameId == hash.FrameId && model.Callers.Count > 0, "The inspector showed the selected method");
            Assert.Contains(model.Callers, caller => caller.Method == "WpfStudio.TraceWorkload.Orders.PriceOrder(int)");
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-hot-spots.png"));

            model.SelectedView = PerformanceProfilerViewModel.FlameView;
            await Until(() => model.Flame is { Nodes.Count: > 1 }, "The flame graph loaded");
            Assert.True(Descendants<FlameGraph>(pane).First(g => g.IsVisible).ActualHeight > 100);
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-flame-graph.png"));

            model.SelectedView = PerformanceProfilerViewModel.CallTreeView;
            await Until(() => model.CallTree.Count > 0, "The call tree loaded");
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-call-tree.png"));

            // Events: the round throws, waits for a lock and runs spans, and each is an exact event.
            model.SelectedView = PerformanceProfilerViewModel.EventsView;
            await Until(() => model.Events.Count > 0, "The events loaded");
            Screenshot(pane, Path.Combine(root, "artifacts/screenshots/performance-events.png"));

            await model.CloseTraceCommand.ExecuteAsync(null);
            Assert.False(model.HasTrace);
            Assert.Empty(model.Traces);
            // Closing and reopening the docked workbench keeps its view and its view model.
            tab.Close();
            await Idle();
            shell.ShowToolCommand.Execute("Performance");
            await Idle();
            Assert.Same(pane, Descendants<PerformanceProfilerPane>((System.Windows.DependencyObject)manager.Layout.Descendents().OfType<LayoutDocument>().Single(d => d.ContentId == "Performance").Content).Single());
        }
        finally
        {
            if (!fixture.HasExited) fixture.Kill();
        }

        async Task Until(Func<bool> condition, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Expected within a minute: {what}. The workbench says: {model.Status}");
                await Task.Delay(20);
            }
            await Idle();
        }

        static async Task Command(Process process, string command)
        {
            await process.StandardInput.WriteLineAsync(command);
            await process.StandardInput.FlushAsync();
            Assert.Equal("DONE", await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)));
        }
    }
}
