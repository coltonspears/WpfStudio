using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.Contracts;
using WpfStudio.Core;

namespace WpfStudio.Runtime.Terminal;

/// <summary>
/// Reusable presentation adapter: owns browser events, resize and render acknowledgements.
/// A renderer lives as long as its session, so WPF reparenting and tab virtualization retain scrollback.
/// It marshals through its own <c>Dispatcher</c> rather than <see cref="IUiDispatcher"/>: XAML creates
/// it out of the container's reach, and a control hosting WebView2 cannot run without WPF, so the abstraction would buy nothing.
/// </summary>
public sealed partial class TerminalSurface : ContentControl
{
    // One renderer per session across every surface that shows it. A session can end on any thread, and each surface belongs to the dispatcher that created it.
    private static readonly Lock RenderersGate = new();
    private static readonly Dictionary<ConPtySession, Renderer> Renderers = [];
    private static Renderer RendererFor(ConPtySession session, System.Windows.Threading.Dispatcher dispatcher, string profile)
    {
        lock (RenderersGate)
        {
            if (!Renderers.TryGetValue(session, out var renderer)) Renderers.Add(session, renderer = new Renderer(session, dispatcher, profile));
            return renderer;
        }
    }
    /// <summary>Forgets the session's renderer, or only <paramref name="expected"/> when given, and returns it for disposal.</summary>
    private static Renderer? ForgetRenderer(ConPtySession session, Renderer? expected = null)
    {
        lock (RenderersGate)
        {
            if (!Renderers.TryGetValue(session, out var current) || expected is not null && !ReferenceEquals(current, expected)) return null;
            Renderers.Remove(session);
            return current;
        }
    }
    /// <summary>
    /// The folder renderers take their browser from; null, as WpfStudio leaves it, takes the installed WebView2 Runtime. Tests set it
    /// to start a renderer that cannot start. It goes to CreateAsync itself because the WEBVIEW2_BROWSER_EXECUTABLE_FOLDER variable is
    /// not always honoured: on GitHub's runners the installed runtime was used with it set to an empty folder.
    /// </summary>
    internal static string? BrowserExecutableFolder { get; set; }
    /// <summary>
    /// WpfStudio's data folder for the terminals under an element; their browser keeps its profile in the folder's WebView2 subfolder.
    /// It is inherited, so a window sets it once, and without it the profile is under <see cref="AppPaths.DataDirectory"/>. A profile
    /// has one browser process for every program that uses it, and that process refuses a program set up differently from the one
    /// that started it: with one fixed folder, no test host could show a terminal (0x8007139F) while a WpfStudio had one open.
    /// </summary>
    public static readonly DependencyProperty DataFolderProperty = DependencyProperty.RegisterAttached("DataFolder", typeof(string), typeof(TerminalSurface), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static string? GetDataFolder(DependencyObject element) => (string?)element.GetValue(DataFolderProperty);
    public static void SetDataFolder(DependencyObject element, string? value) => element.SetValue(DataFolderProperty, value);
    internal string ProfileFolder => Path.Combine(GetDataFolder(this) is { Length: > 0 } folder ? folder : AppPaths.DataDirectory, "WebView2");

    /// <summary>What the terminals under an element ask for their look, the clipboard and links. It is inherited, so a window sets it once.</summary>
    public static readonly DependencyProperty HostProperty = DependencyProperty.RegisterAttached(nameof(Host), typeof(ITerminalHost), typeof(TerminalSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static ITerminalHost? GetHost(DependencyObject element) => (ITerminalHost?)element.GetValue(HostProperty);

    public static void SetHost(DependencyObject element, ITerminalHost? value) => element.SetValue(HostProperty, value);

    /// <summary>
    /// Whether something else in the window is shown over the terminals under an element. They are drawn over it unless they know.
    /// It is inherited, so a window sets it once, where its terminals are.
    /// </summary>
    public static readonly DependencyProperty IsCoveredProperty = DependencyProperty.RegisterAttached(
        "IsCovered",
        typeof(bool),
        typeof(TerminalSurface),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, OnIsCoveredChanged));

    /// <summary>
    /// Gets whether something else in the window is shown over the terminals under an element.
    /// </summary>
    public static bool GetIsCovered(DependencyObject element) => (bool)element.GetValue(IsCoveredProperty);

    /// <summary>
    /// Sets whether something else in the window is shown over the terminals under an element.
    /// </summary>
    public static void SetIsCovered(DependencyObject element, bool value) => element.SetValue(IsCoveredProperty, value);

    private readonly TerminalStill _still;

    // A pane in a window of its own inherits nothing from the main window, which owns that window.
    private ITerminalHost? Host => GetHost(this) ?? (Window.GetWindow(this)?.Owner is { } owner ? GetHost(owner) : null);

    public static readonly DependencyProperty SessionProperty = DependencyProperty.Register(nameof(Session), typeof(ConPtySession), typeof(TerminalSurface), new PropertyMetadata(null, Changed));
    public ConPtySession? Session { get => (ConPtySession?)GetValue(SessionProperty); set => SetValue(SessionProperty, value); }
    public TerminalSurface()
    {
        _still = new TerminalStill(this);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Content = null;
    }

    /// <inheritdoc/>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        ShowOrCover();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        _still.Draw(drawingContext, Host is { } host ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(host.Look.Colours.Background)) : null);
    }

    private static void OnIsCoveredChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is TerminalSurface surface)
        {
            surface.ShowOrCover();
        }
    }

    // A browser goes from one surface to another with its session, so each surface brings it into the state it is in itself.
    private void ShowOrCover()
    {
        if (Content is not WebView2 browser)
        {
            _still.Clear();

            return;
        }

        if (GetIsCovered(this))
        {
            _still.CoverAsync(browser).Forget();
        }
        else
        {
            _still.Uncover(browser);
        }
    }
    private static void Changed(DependencyObject value, DependencyPropertyChangedEventArgs args) { var surface = (TerminalSurface)value; if (surface.IsLoaded) surface.Attach(); }
    // AttachAsync reports a renderer that cannot start; this covers it failing while it does.
    private void Attach() => AttachAsync().Forget(fault => _ = Dispatcher.BeginInvoke(() => Content = new TextBlock { Text = "Terminal renderer stopped: " + fault.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) }));
    private async Task AttachAsync()
    {
        if (Session is not { } session || session.IsClosed) return;
        Renderer? renderer = null;
        try
        {
            renderer = RendererFor(session, Dispatcher, ProfileFolder);
            renderer.Host ??= Host;
            if (session.IsClosed)
            {
                ForgetRenderer(session, renderer)?.Dispose();
                return;
            }
            if (renderer.Owner is { } previous && previous != this) previous.Content = null;
            renderer.Owner = this;
            Content = renderer.Browser;
            await renderer.InitializeAsync();
            if (renderer.Browser.CoreWebView2 is { } core) core.PostWebMessageAsJson("{\"type\":\"fit\"}");
        }
        catch (Exception ex)
        {
            // The renderer is only a view of the session. The shell keeps running and its output waits in the session's bounded channel for the next renderer.
            if (renderer is not null)
            {
                ForgetRenderer(session, renderer);
                renderer.Dispose();
            }
            if (ReferenceEquals(Session, session)) Content = RendererFailure(ex.Message);
        }
    }
    [RelayCommand] private Task RetryRendererAsync() => AttachAsync();
    private StackPanel RendererFailure(string reason) => new()
    {
        Margin = new Thickness(16),
        Children =
        {
            new TextBlock { Text = "Terminal renderer could not start. Your shell session is still running. Ensure the Microsoft Edge WebView2 Runtime is installed, then retry.\n" + reason, TextWrapping = TextWrapping.Wrap },
            new Button { Content = "Retry renderer", Command = RetryRendererCommand, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }
        }
    };

    private sealed partial class Renderer : IDisposable
    {
        private readonly ConPtySession session;
        private readonly System.Windows.Threading.Dispatcher dispatcher;
        private readonly string profile;
        private readonly CancellationTokenSource lifetime = new();
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? acknowledgement;
        private Task? initialization;
        private int failed;
        private int disposed;
        public TerminalSurface? Owner { get; set; }
        public WebView2 Browser { get; } = new();
        public Renderer(ConPtySession session, System.Windows.Threading.Dispatcher dispatcher, string profile)
        {
            this.session = session;
            this.dispatcher = dispatcher;
            this.profile = profile;
            session.Closed += OnSessionClosed;
            if (session.IsClosed) OnSessionClosed();
        }
        private void OnSessionClosed() => _ = dispatcher.BeginInvoke(() =>
        {
            ForgetRenderer(session, this);
            Dispose();
        });
        public Task InitializeAsync() => initialization ??= InitializeCoreAsync();
        private async Task InitializeCoreAsync()
        {
            var environment = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: BrowserExecutableFolder, userDataFolder: profile);
            await Browser.EnsureCoreWebView2Async(environment);
            var core = Browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false; core.Settings.AreDefaultContextMenusEnabled = false; core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false; core.Settings.IsPasswordAutosaveEnabled = false;
            core.SetVirtualHostNameToFolderMapping("terminal.wpfstudio.local", Path.Combine(AppContext.BaseDirectory, "Assets", "Terminal"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith("https://terminal.wpfstudio.local/", StringComparison.Ordinal)) e.Cancel = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += ProcessFailed;
            await FollowLookAsync(core);
            core.Navigate("https://terminal.wpfstudio.local/index.html");
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(20), lifetime.Token);
            PumpAsync().Forget();
        }
        private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (!args.Source.StartsWith("https://terminal.wpfstudio.local/", StringComparison.Ordinal)) return;
            try
            {
                using var document = JsonDocument.Parse(args.WebMessageAsJson);
                var root = document.RootElement;
                switch (root.GetProperty("type").GetString())
                {
                    case "ready": ready.TrySetResult(); break;
                    case "ack": acknowledgement?.TrySetResult(); break;
                    case "input": SendInputAsync(root.GetProperty("data").GetString() ?? "").Forget(); break;
                    case "resize": session.Resize(root.GetProperty("cols").GetInt32(), root.GetProperty("rows").GetInt32()); break;
                    default: OnHostMessage(root); break;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or System.Runtime.InteropServices.COMException) { }
        }
        private async Task SendInputAsync(string value) { try { await session.WriteAsync(value, lifetime.Token); } catch (Exception ex) when (ex is OperationCanceledException or System.Threading.Channels.ChannelClosedException) { } }
        private async Task PumpAsync()
        {
            var completedNormally = false;
            try
            {
                await foreach (var chunk in session.Output.ReadAllAsync(lifetime.Token))
                {
                    acknowledgement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var json = JsonSerializer.Serialize(new { type = "output", data = Convert.ToBase64String(chunk) });
                    await dispatcher.InvokeAsync(() => Browser.CoreWebView2?.PostWebMessageAsJson(json));
                    await acknowledgement.Task.WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token); // xterm acknowledges after parsing; pipe backpressure is bounded.
                }
                await dispatcher.InvokeAsync(() => Browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"ended\"}"));
                completedNormally = true;
            }
            catch (Exception) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or TimeoutException or System.Runtime.InteropServices.COMException)
            { await FailAsync("Terminal renderer stopped responding. " + ex.Message); }
            finally
            {
                if (!completedNormally || session.IsClosed || Volatile.Read(ref disposed) != 0)
                {
                    var forgotten = ForgetRenderer(session, this);
                    if (forgotten is not null || session.IsClosed)
                        _ = dispatcher.BeginInvoke(Dispose);
                }
            }
        }
        private void ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
        {
            if (args.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.FrameRenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
            var message = "Terminal renderer stopped (" + args.ProcessFailedKind + ").";
            // Before the page reports ready this is an initialisation failure, which the attaching surface recovers from.
            if (!ready.TrySetException(new InvalidOperationException(message))) FailAsync(message).Forget();
        }
        private async Task FailAsync(string message)
        {
            if (Interlocked.Exchange(ref failed, 1) != 0 || Volatile.Read(ref disposed) != 0) return;
            var owner = Owner;
            lifetime.Cancel(); acknowledgement?.TrySetCanceled(); ready.TrySetCanceled();
            try { await session.DisposeAsync(); }
            finally
            {
                await dispatcher.InvokeAsync(() =>
                {
                    ForgetRenderer(session, this);
                    Dispose();
                    if (owner is not null && ReferenceEquals(owner.Session, session))
                        owner.Content = new TextBlock { Text = message + "\nClose this terminal and create a new session.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };
                });
            }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            session.Closed -= OnSessionClosed;
            Host = null;
            lifetime.Cancel(); acknowledgement?.TrySetCanceled();
            ready.TrySetCanceled();
            if (Owner is not null) Owner.Content = null;
            if (Browser.CoreWebView2 is { } core) { core.WebMessageReceived -= OnMessage; core.ProcessFailed -= ProcessFailed; }
            Browser.Dispose(); lifetime.Dispose();
        }
    }
}
