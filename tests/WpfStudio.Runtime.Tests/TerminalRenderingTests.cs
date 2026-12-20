using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Runtime.Tests;

public sealed class TerminalRenderingTests
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>
    /// A data folder of the test's own, which each test sets on its window as WpfStudio's main window does. The profile under WpfStudio's
    /// own data folder belongs to a running WpfStudio's browser, which refuses a test host: both tests failed while one had a terminal open.
    /// </summary>
    private static DirectoryInfo OwnDataFolder() => Directory.CreateTempSubdirectory("WpfStudio.Terminal.");

    /// <summary>The browser lets go of its profile a moment after its last view closes. A folder it still holds after ten seconds is left to the temporary folder's own clean-up.</summary>
    private static async Task RemoveAsync(DirectoryInfo data)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                data.Delete(recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250);
            }
        }
    }

    [Fact]
    public async Task BundledXtermRendersRealConPtyOutputAndSurvivesReparenting()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = OwnDataFolder();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var window = new Window { Width = 700, Height = 300, Opacity = 0, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            TerminalSurface.SetDataFolder(window, data.FullName);
            window.Loaded += async (_, _) =>
            {
                ConPtySession? session = null;
                try
                {
                    long hostBefore = Process.GetCurrentProcess().WorkingSet64;
                    var startup = Stopwatch.StartNew();
                    session = new ConPtySession(Environment.GetEnvironmentVariable("COMSPEC")!, "/Q", Path.GetTempPath());
                    var first = new TerminalSurface { Session = session };
                    window.Content = first;
                    // A guard against a hang, not a time budget: on a loaded CI runner the browser's cold start alone has taken 25 seconds.
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                    WebView2? browser = null;
                    while (!timeout.IsCancellationRequested)
                    {
                        await Task.Delay(100, timeout.Token);
                        browser = first.Content as WebView2;
                        if (browser?.CoreWebView2 is not null && await browser.ExecuteScriptAsync("typeof terminal") == "\"object\"") break;
                    }
                    Assert.NotNull(browser?.CoreWebView2);
                    Assert.True(Directory.Exists(Path.Combine(data.FullName, "WebView2")), "The browser's profile is not in the data folder its window names.");
                    var processes = browser!.CoreWebView2.Environment.GetProcessInfos();
                    long browserWorkingSet = 0;
                    foreach (var information in processes)
                    {
                        try
                        {
                            using var process = Process.GetProcessById(information.ProcessId);
                            browserWorkingSet += process.WorkingSet64;
                        }
                        catch (ArgumentException) { }
                    }
                    using var shellProcess = Process.GetProcessById(session.ProcessId);
                    var metrics = new
                    {
                        Label = "First live terminal in hidden WPF integration test; host delta includes JIT/runtime/test overhead; WebView2 environment memory may be shared between terminal sessions",
                        FirstTerminalReadyMs = Math.Round(startup.Elapsed.TotalMilliseconds),
                        TestHostBeforeBytes = hostBefore,
                        TestHostAfterBytes = Process.GetCurrentProcess().WorkingSet64,
                        TestHostDeltaBytes = Process.GetCurrentProcess().WorkingSet64 - hostBefore,
                        WebView2EnvironmentWorkingSetBytes = browserWorkingSet,
                        WebView2ProcessCount = processes.Count,
                        ShellWorkingSetBytes = shellProcess.WorkingSet64,
                        CapturedUtc = DateTime.UtcNow
                    };
                    for (var root = new DirectoryInfo(AppContext.BaseDirectory); root is not null; root = root.Parent)
                    {
                        if (!Directory.Exists(Path.Combine(root.FullName, "src/WpfStudio.Runtime"))) continue;
                        var report = Path.Combine(root.FullName, "artifacts/performance/terminal-feature.json");
                        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
                        await File.WriteAllTextAsync(report, JsonSerializer.Serialize(metrics, IndentedJson));
                        break;
                    }
                    await session.WriteAsync("echo RENDER_READY\r", timeout.Token);
                    const string transcript = "Array.from({length:terminal.buffer.active.length},(_,i)=>terminal.buffer.active.getLine(i).translateToString()).join('\\n')";
                    string rendered = "";
                    while (!rendered.Contains("RENDER_READY"))
                    {
                        await Task.Delay(100, timeout.Token);
                        rendered = await browser!.ExecuteScriptAsync(transcript);
                    }
                    var second = new TerminalSurface { Session = session };
                    window.Content = second;
                    await Task.Delay(150, timeout.Token);
                    Assert.Same(browser, second.Content);
                    Assert.Contains("RENDER_READY", await browser!.ExecuteScriptAsync(transcript));
                    var beforeColumns = int.Parse(await browser.ExecuteScriptAsync("terminal.cols"));
                    window.Width = 1000;
                    window.Height = 450;
                    await Task.Delay(250, timeout.Token);
                    Assert.True(int.Parse(await browser.ExecuteScriptAsync("terminal.cols")) > beforeColumns);
                    await session.WriteAsync("for /L %i in (1,1,1000) do @echo FLOW_%i\r", timeout.Token);
                    do
                    {
                        await Task.Delay(100, timeout.Token);
                        rendered = await browser.ExecuteScriptAsync(transcript);
                    } while (!rendered.Contains("FLOW_1000"));
                    Assert.Equal("true", await browser.ExecuteScriptAsync("search.findPrevious('RENDER_READY')"));
                    // Crash only this terminal's renderer, then verify controlled teardown rather than an ACK deadlock.
                    browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}").Forget();
                    while (second.Content is not TextBlock) await Task.Delay(100, timeout.Token);
                    Assert.Contains("renderer stopped", ((TextBlock)second.Content).Text);
                    await shellProcess.WaitForExitAsync(timeout.Token);
                    completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
                finally
                {
                    if (session is not null) await session.DisposeAsync();
                    window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            };
            window.Show();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Terminal renderer integration test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(150));
        }
        finally
        {
            await RemoveAsync(data);
        }
    }

    [Fact]
    public async Task TheProfileIsInTheDataFolderAnAncestorNamesAndOtherwiseInWpfStudiosOwn()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var step = "starting";
        var thread = new Thread(() =>
        {
            try
            {
                Volatile.Write(ref step, "creating its first WPF elements");
                var surface = new TerminalSurface();
                var pane = new Border { Child = new Grid { Children = { surface } } };
                // Where an installed WpfStudio has always kept it, unless WPFSTUDIO_DATA_DIRECTORY moves all of its data.
                Volatile.Write(ref step, "reading the profile folder with no data folder set");
                Assert.Equal(Path.Combine(AppPaths.DataDirectory, "WebView2"), surface.ProfileFolder);
                Volatile.Write(ref step, "reading the profile folder under a pane that names one");
                var elsewhere = Path.Combine(Path.GetTempPath(), "WpfStudio.Elsewhere");
                TerminalSurface.SetDataFolder(pane, elsewhere);
                Assert.Equal(Path.Combine(elsewhere, "WebView2"), surface.ProfileFolder);
                completion.TrySetResult();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }) { IsBackground = true, Name = "Terminal profile folder test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        // A guard against a hang, not a time budget: this thread sets up WPF from nothing while the run's other classes start
        // shells, browsers and builds, and on a loaded runner it was not done after 20 seconds. Should it hang, the failure names the step.
        try
        {
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(120));
        }
        catch (TimeoutException)
        {
            Assert.Fail($"The test's thread was still {Volatile.Read(ref step)} after two minutes.");
        }
    }

    // Shares this class with the other WebView2 test because the override is process-wide: xunit runs a class's tests one at a time.
    [Fact]
    public async Task RendererInitializationFailureKeepsTheShellAndRetryAttachesANewRenderer()
    {
        var noBrowser = Directory.CreateTempSubdirectory("WpfStudio.NoWebView2.");
        var data = OwnDataFolder();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var window = new Window { Width = 700, Height = 300, Opacity = 0, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            TerminalSurface.SetDataFolder(window, data.FullName);
            window.Loaded += async (_, _) =>
            {
                ConPtySession? session = null;
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                    session = new ConPtySession(Environment.GetEnvironmentVariable("COMSPEC")!, "/Q", Path.GetTempPath());
                    using var shell = Process.GetProcessById(session.ProcessId);
                    TerminalSurface.BrowserExecutableFolder = noBrowser.FullName;
                    var surface = new TerminalSurface { Session = session };
                    window.Content = surface;
                    while (surface.Content is not StackPanel) await Task.Delay(50, timeout.Token);
                    var failure = (StackPanel)surface.Content;
                    Assert.Contains("still running", ((TextBlock)failure.Children[0]).Text);
                    Assert.False(shell.HasExited);
                    TerminalSurface.BrowserExecutableFolder = null;
                    await session.WriteAsync("echo RETRY_READY\r", timeout.Token); // Output written with no renderer reaches the next one.
                    ((Button)failure.Children[1]).Command.Execute(null);
                    WebView2? browser = null;
                    while (browser?.CoreWebView2 is null || await browser.ExecuteScriptAsync("typeof terminal") != "\"object\"")
                    {
                        await Task.Delay(100, timeout.Token);
                        browser = surface.Content as WebView2;
                    }
                    const string transcript = "Array.from({length:terminal.buffer.active.length},(_,i)=>terminal.buffer.active.getLine(i).translateToString()).join('\\n')";
                    string rendered = "";
                    while (!rendered.Contains("RETRY_READY"))
                    {
                        await Task.Delay(100, timeout.Token);
                        rendered = await browser.ExecuteScriptAsync(transcript);
                    }
                    Assert.False(shell.HasExited);
                    completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
                finally
                {
                    TerminalSurface.BrowserExecutableFolder = null;
                    if (session is not null) await session.DisposeAsync();
                    window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            };
            window.Show();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Terminal renderer retry test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(50));
        }
        finally
        {
            noBrowser.Delete(recursive: true);
            await RemoveAsync(data);
        }
    }
}
