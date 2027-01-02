using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core;
using WpfStudio.Extensions.Host.Contexts;

namespace WpfStudio.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "The composition root owns the main window and reports startup failures before any dialog service exists.")]
public partial class App : Application
{
    /// <summary>
    /// Starts WpfStudio without any extension.
    /// </summary>
    private const string SafeModeOption = "--safe-mode";

    private IHost? _host;
    private static TimeSpan SinceProcessStart()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return DateTime.Now - process.StartTime;
    }
#pragma warning disable VSTHRD100 // A WPF override; its body catches and reports startup failures.
    protected override async void OnStartup(StartupEventArgs e)
#pragma warning restore VSTHRD100
    {
        base.OnStartup(e);
        Behaviors.TrimmedText.ShowEverywhere();
        Behaviors.MenuRoom.FollowScreens();
        Behaviors.SubmenuHover.WatchMenus();
        // Started by Help > Check for updates from a staged package: install it over the closing WpfStudio instead of running the IDE.
        if (WpfStudio.Core.Updates.UpdateCommandLine.TryParseApply(e.Args, out var update)) { Shutdown(await UpdateInstallation.RunAsync(update)); return; }
        var faults = new UnhandledFaultReporter(Dispatcher, AppPaths.DataDirectory, () => _host?.Services.GetService<ILogger<App>>(), (status, details) =>
        {
            if (MainWindow?.DataContext is not ShellViewModel shell) return;
            shell.Status = status; shell.AppendOutput(details);
        });
        DispatcherUnhandledException += (_, args) => args.Handled = faults.Report(args.Exception, "UI thread");
        TaskScheduler.UnobservedTaskException += (_, args) => { args.SetObserved(); faults.Report(args.Exception, "background task"); };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error)
            {
                _host?.Services.GetService<ExtensionSession>()?.Blame(error);
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => faults.Report(args.ExceptionObject as Exception ?? new InvalidOperationException(args.ExceptionObject?.ToString()), "process");
        UiThreadMonitor? uiThread = null;
        ResponsivenessProbe? threadPool = null;
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            var builder = Host.CreateApplicationBuilder(e.Args);
            builder.Logging.ClearProviders();
            // By factory so the container owns it: disposing the host writes the last queued lines. An instance given to AddProvider is never disposed.
            builder.Services.AddSingleton<ILoggerProvider>(sp => new StudioLogProvider(sp.GetRequiredService<IOptions<StudioPaths>>().Value.DataDirectory));
            builder.Services.AddWpfStudio(new UiDispatcher(Dispatcher));
            _host = builder.Build(); await _host.StartAsync();
            // Watching starts before the shell and the window exist, so what building them costs the UI thread is measured too.
            var perf = _host.Services.GetRequiredService<PerfMonitor>();
            var performance = _host.Services.GetRequiredService<PerfLog>();
            uiThread = new UiThreadMonitor(Dispatcher, perf);
            threadPool = ResponsivenessProbe.ForThreadPool(perf);
            try { uiThread.Start(); threadPool.Start(); }
            catch (Exception ex) { _host.Services.GetService<ILogger<App>>()?.LogWarning(ex, "Performance monitoring could not start"); }
            var shell = _host.Services.GetRequiredService<ShellViewModel>();
            var window = _host.Services.GetRequiredService<MainWindow>();
            window.DataContext = shell; MainWindow = window;
            performance.Noticed += notice => { _ = Dispatcher.BeginInvoke(() => shell.AppendOutput(notice)); };
#pragma warning disable VSTHRD101 // A WPF event handler; the awaits below are guarded.
            window.Closed += async (_, _) =>
            {
                // The session's measurements, written while the host that owns the log is still whole.
                try { uiThread?.Dispose(); threadPool?.Dispose(); performance.WriteReport(); }
                catch (Exception) { /* A report that cannot be written must not keep the application from closing. */ }
                try
                {
                    _host.Services.GetRequiredService<ExtensionSession>().Stop();
                }
                catch (Exception ex)
                {
                    File.AppendAllText(Path.Combine(AppPaths.DataDirectory, "shutdown-error.log"), ex.ToString());
                }

                try { await _host.StopAsync(TimeSpan.FromSeconds(5)); if (_host is IAsyncDisposable asyncHost) await asyncHost.DisposeAsync(); else _host.Dispose(); }
                catch (Exception ex) { File.AppendAllText(Path.Combine(AppPaths.DataDirectory, "shutdown-error.log"), ex.ToString()); }
                finally { Shutdown(); }
            };
#pragma warning restore VSTHRD101
            await window.ShowWhenBoundAsync();
            perf.Record(PerfAreas.Startup, "window shown, since the process started", SinceProcessStart());
            try { await shell.InitializeAsync(e.Args); }
            catch (Exception ex) { shell.Status = ex.Message; shell.AppendOutput(ex.ToString()); }
            RecentSolutionsJumpList.Attach(this, shell.RecentWorkspaces);
            perf.Record(PerfAreas.Startup, "shell initialized, since the process started", SinceProcessStart());

            // Last, so that no extension can hold up the window or the solution.
            try
            {
                _ = _host.Services.GetRequiredService<WindowStates>();
                _host.Services.GetRequiredService<IdeStateWatcher>().Start();
                _host.Services.GetRequiredService<EditorProblems>().Start();
                FileTypes.Others = _host.Services.GetRequiredService<IFileTypeSource>();
                await _host.Services.GetRequiredService<ExtensionSession>().StartAsync(e.Args.Contains(SafeModeOption) ? SessionMode.Safe : SessionMode.Normal);
            }
            catch (Exception ex)
            {
                shell.Status = "Extensions could not be read: " + ex.Message;
                shell.AppendOutput(ex.ToString());
            }
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.AppendAllText(Path.Combine(AppPaths.DataDirectory, "startup-error.log"), ex.ToString() + Environment.NewLine);
            MessageBox.Show(ex.Message + "\n\nDetails: " + Path.Combine(AppPaths.DataDirectory, "startup-error.log"), "WpfStudio could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            await DisposeStartupResourcesAsync(uiThread, threadPool, _host);
            _host = null;
            Shutdown(1);
        }
    }

    internal static async Task DisposeStartupResourcesAsync(IDisposable? uiThread, IDisposable? threadPool, IHost? host)
    {
        try { uiThread?.Dispose(); } catch (Exception) { }
        try { threadPool?.Dispose(); } catch (Exception) { }
        try
        {
            if (host is IAsyncDisposable asyncHost) await asyncHost.DisposeAsync();
            else host?.Dispose();
        }
        catch (Exception) { }
    }
}
