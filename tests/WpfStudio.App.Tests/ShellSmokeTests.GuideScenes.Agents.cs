using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AvalonDock;
using AvalonDock.Layout;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Views;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's coding agent scenes; see ShellSmokeTests.GuideScenes.cs for the shared helpers.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> AgentGuideScenes() => new()
    {
        ["agents"] = RecordAgentsAsync,
        ["mcp"] = RecordMcpAsync,
    };

    /// <summary>The stand-in agent the scenes add: a batch file that only echoes, so no real agent, account or sign-in appears.</summary>
    private const string GuideAgentName = "Practice agent", GuideAgentCommand = "practice-agent";

    private const string GuideAgentScript = """
        @echo off
        title Practice agent
        echo Practice agent: a stand-in for a coding agent's program.
        echo.
        echo Working in %CD%
        if defined WPFSTUDIO_MCP_URL (echo WpfStudio's tools: %WPFSTUDIO_MCP_URL%) else (echo WpfStudio's tools: not connected)
        echo.
        :ask
        set "line="
        set /p "line=> "
        if defined line echo I would start on: %line%
        echo.
        goto ask
        """;

    private static async Task RecordAgentsAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var agents = await GuideAgentsStageAsync(stage, withPracticeAgent: false);
        using var layout = GuideAgentsLayout(stage);
        recorder.Beat("Configure a coding agent",
            "Configure a coding agent. WpfStudio runs Claude Code, Codex, Cursor or a terminal program of your own in its Agents pane, in the folder of the solution you have open.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Agents › Coding agents. Each agent shows its program, or how to install it.",
            "Choose Tools, then Agents, then Coding agents. Each built-in agent shows where its program was found, or the command that installs it.");
        var settings = await GuideAgentsSettingsAsync(stage, recorder, "Coding agents…");
        var programs = GuideAgentsHeading(settings, "PROGRAMS");
        GuideAgentsScrollTo(settings, programs, 90);
        var rows = Descendants<ItemsControl>(settings).First(control => control is not Selector && ReferenceEquals(control.ItemsSource, agents.Agents));
        recorder.Focus(GuideAgentsArea(stage, 24, programs, GuideAgentsRowOf(rows, agents.Agents[0]), GuideAgentsRowOf(rows, agents.Agents[1])));
        await recorder.Hold(3);

        recorder.Beat("Under Add your own agent, enter a name and the program that starts it, and choose Add.",
            "This recording uses a harmless stand-in for an agent. Under Add your own agent, give it a name and the program that starts it, then choose Add.");
        var addHeading = GuideAgentsHeading(settings, "ADD YOUR OWN AGENT");
        GuideAgentsScrollTo(settings, addHeading, 220);
        var name = GuideRecorder.Named<TextBox>(settings, "New agent name");
        var program = GuideRecorder.Named<TextBox>(settings, "New agent program");
        var add = Descendants<Button>(settings).First(button => button.IsVisible && button.Command == agents.AddAgentCommand);
        recorder.Focus(GuideAgentsArea(stage, 30, addHeading, name, add));
        await recorder.Type(name, GuideAgentName, perFrame: 3);
        await recorder.Type(program, GuideAgentCommand, perFrame: 3);
        await recorder.Hold(0.6);
        await recorder.Click(add);
        await recorder.Until(() => agents.Agents.Any(item => item.Name == GuideAgentName && item.IsDetected), "the new agent");
        await recorder.Hold(1);

        recorder.Beat("Check its row: where the program was found, and the arguments each session gets.",
            "Its row in the list shows where the program was found, the arguments every session gets, and the arguments added only when it is connected to WpfStudio's tools.");
        var practice = agents.Agents.First(item => item.Name == GuideAgentName);
        await Idle();
        var row = GuideAgentsRowOf(rows, practice);
        GuideAgentsScrollTo(settings, row, 160);
        recorder.Focus(row, 24);
        await recorder.Hold(1.2);
        await recorder.PointAt(GuideRecorder.Named<TextBox>(row, "Arguments"), 1);
        await recorder.PointAt(GuideRecorder.Named<TextBox>(row, "Arguments for WpfStudio's tools"), 1.5);

        recorder.Beat("Choose it as the Default agent: New session starts it.",
            "Choose it as the default agent. New session, and Send to agent, start the default agent when no session is running.");
        var group = GuideAgentsHeading(settings, "CODING AGENTS");
        GuideAgentsScrollTo(settings, group, 90);
        var defaultAgent = GuideRecorder.Named<ComboBox>(settings, "Default agent");
        recorder.Focus(GuideAgentsArea(stage, 24, group, defaultAgent, GuideAgentsRowAfter(settings, defaultAgent)));
        await GuideChooseAsync(recorder, defaultAgent, GuideAgentName);
        await recorder.Until(() => agents.DefaultAgent?.Name == GuideAgentName, "the default agent");
        await recorder.Hold(1.5);

        recorder.Beat("Close Settings, open View › Agents, and choose New session.",
            "Close Settings, and open View, then Agents. New session starts the default agent in the solution's folder.");
        await GuideAgentsCloseSettingsAsync(stage, recorder);
        agents.Status = "";
        recorder.Focus((Rect?)null);
        await GuideMenuPathAsync(recorder, "_View", "Agents");
        await recorder.Until(() => recorder.FindAll<AgentsPane>().Any(pane => pane.IsVisible && pane.ActualWidth > 200), "the Agents pane");
        var pane = recorder.Find<AgentsPane>(pane => pane.IsVisible);
        recorder.Focus(pane, 8);
        await recorder.Hold(1.2);
        var newSession = Descendants<Button>(pane).First(button => button.Command == agents.NewSessionCommand);
        await recorder.Click(newSession, 0.4);
        await recorder.Until(() => agents.SelectedSession is { IsRunning: true }, "the session to start");
        var session = agents.SelectedSession!;
        using var terminal = await GuideAgentsTerminalAsync(recorder, pane, "Working in");
        recorder.Focus(GuideAgentsSessionArea(stage, pane, newSession, terminal.Surface));
        await recorder.Hold(2);

        recorder.Beat("Its tab shows the command line. Stop, restart or close each session on its own.",
            "The session's tab shows how it is going and the command line it started with. Stop, restart or close a session without touching the others.");
        var bar = (FrameworkElement)VisualTreeHelper.GetParent(Descendants<TextBlock>(pane).First(text => text.Text == session.CommandLine));
        recorder.Focus(bar, 24);
        await recorder.Hold(1);
        await recorder.PointAt(GuideRecorder.Named<Button>(pane, "Stop session"), 0.8);
        await recorder.PointAt(GuideRecorder.Named<Button>(pane, "Restart session"), 0.8);
        await recorder.PointAt(GuideRecorder.Named<Button>(pane, "Close session"), 1);

        recorder.Beat("Choose Prompts and pick one: it is typed into the session, and you press Enter.",
            "Choose Prompts, and pick one. It is typed into the agent's prompt, and nothing is sent until you read it and press Enter.");
        var prompts = GuideRecorder.Named<Button>(pane, "Prompts");
        recorder.Focus(GuideAgentsSessionArea(stage, pane, newSession, terminal.Surface));
        // The pane ends at the window's right edge, where a screen would turn the menu back inside it: here it is right-aligned to
        // the button, as it would open on a maximized window, rather than cut off by the edge of the picture.
        var menu = prompts.ContextMenu!;
        var offset = menu.HorizontalOffset;
        await recorder.Click(prompts, () =>
        {
            menu.PlacementTarget = prompts; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true;
            GuidePump(150);
            menu.HorizontalOffset = Math.Min(0, prompts.ActualWidth - menu.ActualWidth);
            GuidePump(150);
        }, 0.6);
        recorder.Focus(GuideAgentsArea(stage, 30, prompts, prompts.ContextMenu!));
        await recorder.Hold(1);
        var review = recorder.Find<MenuItem>(item => item.DataContext is WpfStudio.Core.Agents.AgentQuickPrompt { Label: "Review my uncommitted changes" });
        // The stand-in never says it is ready for a paste, so the hand-over need not wait the usual twenty seconds for it.
        var ready = CodingAgentsViewModel.ReadyTimeout;
        CodingAgentsViewModel.ReadyTimeout = TimeSpan.FromSeconds(1);
        try
        {
            await recorder.Click(review, () => { GuideInvoke(review, wait: 0); menu.IsOpen = false; menu.HorizontalOffset = offset; GuidePump(400); }, 0.3);
            recorder.Focus(GuideAgentsSessionArea(stage, pane, newSession, terminal.Surface));
            await terminal.RefreshAsync("Review my uncommitted changes");
            await recorder.Hold(3);
        }
        finally { CodingAgentsViewModel.ReadyTimeout = ready; }

        // Off camera: the session ends, the pane goes back to its place.
        terminal.Dispose();
        await agents.CloseCommand.ExecuteAsync(session);
        agents.Status = "";
        await Idle();
    }

    private static async Task RecordMcpAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var agents = await GuideAgentsStageAsync(stage, withPracticeAgent: true);
        var mcp = stage.Shell.Agents;
        var services = (WpfStudio.App.Services.AgentServices)typeof(WpfStudio.App.ViewModels.ShellViewModel).GetField("_agents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stage.Shell)!;
        if (services.Server.Token.Length == 0) await services.Server.InitializeAsync();
        await Idle();
        if (mcp.IsEnabled) { mcp.IsEnabled = false; await GuideWaitAsync(() => !mcp.IsRunning, "the MCP server to stop"); }
        // A fixed port that nothing else on this computer uses, such as another WpfStudio with its own server running.
        static bool Taken(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == port);
        if (Taken(mcp.Port)) mcp.Port = Enumerable.Range(47632, 40).First(port => !Taken(port));
        mcp.SelectedClient = 0;
        await Idle();
        recorder.Beat("Choose what an agent can do",
            "Choose what an agent can do. WpfStudio's MCP server lets a coding agent use the IDE's own tools, and you decide how much it may do.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Agents › MCP server. The server starts off, so nothing listens.",
            "Choose Tools, then Agents, then MCP server. The server is off until you turn it on: nothing listens, and no agent can reach WpfStudio.");
        var settings = await GuideAgentsSettingsAsync(stage, recorder, "MCP server…");
        var tools = GuideAgentsHeading(settings, "SERVER");
        GuideAgentsScrollTo(settings, tools, 70);
        var run = GuideRecorder.Named<CheckBox>(settings, "Run the MCP server");
        var address = GuideRecorder.Named<TextBox>(settings, "MCP server address");
        recorder.Focus(GuideAgentsArea(stage, 24, tools, run, address));
        await recorder.Hold(2.5);

        recorder.Beat("Turn on Run the MCP server. It listens on 127.0.0.1 only, at the address shown.",
            "Turn on Run the MCP server. It listens on this computer only, at the address shown, and refuses requests from other computers and from web pages.");
        recorder.Focus(GuideAgentsArea(stage, 24, tools, run, address));
        await recorder.Click(run);
        await recorder.Until(() => mcp.IsRunning, "the MCP server to start");
        await recorder.Hold(1);
        await recorder.PointAt(address, 1.5);

        recorder.Beat("Keep the token private: it stays hidden here, and Copy puts it on the clipboard.",
            "Every request must carry the token. It stays hidden on screen, and Copy puts it on the clipboard. Treat it like a password.");
        var token = GuideRecorder.Named<TextBox>(settings, "MCP bearer token");
        var tokenHeading = GuideAgentsHeading(settings, "TOKEN");
        GuideAgentsScrollTo(settings, tokenHeading, 200);
        recorder.Focus(GuideAgentsArea(stage, 24, tokenHeading, token, GuideAgentsRowAfter(settings, token)));
        await recorder.Hold(1.2);
        await recorder.PointAt(Descendants<Button>(settings).First(button => button.IsVisible && button.Command == mcp.CopyTokenCommand), 1.5);

        recorder.Beat("Under Permissions, Read is always on. Control the IDE adds recordings, navigation and code changes.",
            "Permissions has its own page. Reading is always allowed: traces, snapshots, the open solution, and your open documents with their unsaved edits. Control the IDE lets an agent start recordings, open files, and rename or format code.");
        await GuideAgentsPageAsync(stage, recorder, settings, WpfStudio.App.ViewModels.ShellViewModel.McpAccessPage);
        var may = GuideAgentsHeading(settings, "WHAT AN AGENT MAY DO");
        GuideAgentsScrollTo(settings, may, 60);
        var control = GuideAgentsToggle(settings, "Control the IDE");
        var build = GuideAgentsToggle(settings, "Build and test");
        var launch = GuideAgentsToggle(settings, "Start programs");
        recorder.Focus(GuideAgentsArea(stage, 20, may, launch));
        await recorder.Hold(1.5);
        await recorder.PointAt(control, 2);

        recorder.Beat("Build and test, and Start programs, run your code: each is a separate choice.",
            "Build and test, and Start programs, both run your own code, so each is a separate choice, and both need Control. Leave them off unless you trust the agent and its task.");
        recorder.Focus(GuideAgentsArea(stage, 20, build, launch));
        await recorder.PointAt(build, 1.5);
        await recorder.PointAt(launch, 1.5);

        recorder.Beat("Back on MCP server, under Connect a client, pick your agent and copy its setup. The token stays hidden.",
            "Back on the MCP server page, under Connect a client, pick your agent. The setup it needs is shown with the token hidden, and Copy takes the text with the real token.");
        await GuideAgentsPageAsync(stage, recorder, settings, WpfStudio.App.ViewModels.ShellViewModel.McpServerPage);
        var clientHeading = GuideAgentsHeading(settings, "CONNECT A CLIENT");
        GuideAgentsScrollTo(settings, clientHeading, 60);
        var client = GuideRecorder.Named<ComboBox>(settings, "MCP client");
        var setup = GuideRecorder.Named<TextBox>(settings, "Client configuration");
        recorder.Focus(GuideAgentsArea(stage, 20, clientHeading, client, GuideAgentsRowAfter(settings, setup)));
        await recorder.Hold(1);
        await GuideChooseAsync(recorder, client, "Claude Code (a project's .mcp.json)");
        await recorder.Hold(2);

        recorder.Beat("In the Agents pane, the dot turns green: new sessions get WpfStudio's tools.",
            "Close Settings. In the Agents pane the dot is now green: sessions started from now on are connected to WpfStudio's tools.");
        await GuideAgentsCloseSettingsAsync(stage, recorder);
        using (GuideAgentsLayout(stage))
        {
            await stage.Shell.OpenAgentsCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => recorder.FindAll<AgentsPane>().Any(pane => pane.IsVisible && pane.ActualWidth > 200), "the Agents pane");
            var pane = recorder.Find<AgentsPane>(pane => pane.IsVisible);
            var connection = Descendants<TextBlock>(pane).First(text => text.Text == agents.ConnectionText);
            recorder.Focus(GuideAgentsArea(stage, 40, (FrameworkElement)VisualTreeHelper.GetParent(connection), Descendants<Button>(pane).First(button => button.Command == agents.NewSessionCommand)));
            await recorder.Hold(3);

            // Off camera: the server stops again and the client list goes back to its first entry.
            mcp.SelectedClient = 0;
            mcp.IsEnabled = false;
            await GuideWaitAsync(() => !mcp.IsRunning, "the MCP server to stop");
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Off camera: the practice project open, so sessions start in its folder; the stand-in agent's batch file on PATH; and
    /// the built-in agents shown as not installed, since their programs' paths on this computer name its user.
    /// </summary>
    private static async Task<CodingAgentsViewModel> GuideAgentsStageAsync(GuideStage stage, bool withPracticeAgent)
    {
        var project = Path.Combine(stage.Practice, "OrderDesk", "CounterApp.csproj");
        if (!string.Equals(stage.Shell.Workspace?.Path, project, StringComparison.OrdinalIgnoreCase)) await stage.Shell.LoadWorkspaceAsync(project);
        var folder = Path.Combine(stage.Practice, "tools");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, GuideAgentCommand + ".cmd"), GuideAgentScript.ReplaceLineEndings("\r\n") + "\r\n");
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Split(Path.PathSeparator).Contains(folder, StringComparer.OrdinalIgnoreCase)) Environment.SetEnvironmentVariable("PATH", folder + Path.PathSeparator + path);
        var agents = stage.Shell.CodingAgents;
        await agents.InitializeAsync();
        await GuideWaitAsync(() => agents.Agents.All(item => item.IsDetected), "the agents' programs");
        var practice = agents.Agents.FirstOrDefault(item => item.Name == GuideAgentName);
        if (!withPracticeAgent && practice is not null)
        {
            agents.RemoveAgentCommand.Execute(practice);
            agents.DefaultAgent = agents.Agents[0];
        }
        else if (withPracticeAgent && practice is null)
        {
            agents.NewAgentName = GuideAgentName;
            agents.NewAgentCommand = GuideAgentCommand;
            agents.AddAgentCommand.Execute(null);
            await GuideWaitAsync(() => agents.Agents.Any(item => item.Name == GuideAgentName && item.IsDetected), "the practice agent");
            agents.DefaultAgent = agents.Agents.First(item => item.Name == GuideAgentName);
        }
        var found = (Dictionary<string, string?>)typeof(CodingAgentsViewModel).GetField("_found", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(agents)!;
        foreach (var item in agents.Agents.Where(item => !item.IsCustom))
        {
            found[item.Agent.Command] = null;
            item.Path = null;
        }
        agents.NewAgentName = agents.NewAgentCommand = agents.NewAgentArguments = "";
        agents.Status = "";
        GuideAgentsHideProfilePaths(stage);
        await Idle();
        return agents;
    }

    /// <summary>Writes a path in the user's profile, such as Cursor's configuration file, as %USERPROFILE%, so no frame shows the user's name.</summary>
    private static void GuideAgentsHideProfilePaths(GuideStage stage)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var text in Descendants<TextBlock>((DependencyObject)stage.Window.Content).Where(text => text.Text.StartsWith(profile, StringComparison.OrdinalIgnoreCase)))
            text.Text = "%USERPROFILE%" + text.Text[profile.Length..];
    }

    /// <summary>A wide Agents pane, with the panes beside it out of the way, until disposed.</summary>
    private static IDisposable GuideAgentsLayout(GuideStage stage)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var anchorable = manager.Layout.Descendents().OfType<LayoutAnchorable>().Single(item => item.ContentId == "Agents");
        if (anchorable.IsAutoHidden) anchorable.ToggleAutoHide();
        var pane = (LayoutAnchorablePane)anchorable.Parent;
        var width = pane.DockWidth;
        pane.DockWidth = new GridLength(860);
        var hidden = manager.Layout.Descendents().OfType<LayoutAnchorable>().Where(item => item.ContentId is "Output" or "Problems" or "TaskList" or "Tasks" or "Tests" or "Search" && item.IsVisible && !item.IsAutoHidden).ToList();
        foreach (var item in hidden.Where(item => !item.IsAutoHidden)) item.ToggleAutoHide();
        return new GuideUndo(() =>
        {
            pane.DockWidth = width;
            foreach (var item in hidden.Where(item => item.IsAutoHidden)) item.ToggleAutoHide();
        });
    }

    /// <summary>Opens one of the pages under Tools › Agents.</summary>
    private static async Task<SettingsView> GuideAgentsSettingsAsync(GuideStage stage, GuideRecorder recorder, string item)
    {
        await GuideMenuPathAsync(recorder, "_Tools", "_Agents", item);
        await recorder.Until(() => recorder.FindAll<SettingsView>().Any(view => view.IsVisible), "Settings");
        var settings = recorder.Find<SettingsView>(view => view.IsVisible);
        await Idle();
        GuideAgentsHideProfilePaths(stage);
        return settings;
    }

    /// <summary>Clicks another page in the page list of the open settings.</summary>
    private static async Task GuideAgentsPageAsync(GuideStage stage, GuideRecorder recorder, SettingsView settings, string page)
    {
        var pages = GuideRecorder.Named<ListBox>(settings, "Settings pages");
        var entry = Descendants<ListBoxItem>(pages).First(entry => entry.Tag as string == page);
        recorder.Focus(GuideAgentsArea(stage, 30, pages));
        await recorder.Hold(0.8);
        await recorder.Click(entry, () => entry.IsSelected = true);
        await recorder.Until(() => stage.Shell.SettingsPage == page, "the page " + page);
        await Idle();
        GuideAgentsHideProfilePaths(stage);
    }

    private static async Task GuideAgentsCloseSettingsAsync(GuideStage stage, GuideRecorder recorder)
    {
        var settings = recorder.Find<SettingsView>(view => view.IsVisible);
        var close = Descendants<Button>(settings).First(button => button.IsVisible && button.Command == stage.Shell.CloseSettingsCommand);
        recorder.Focus(close, 60);
        await recorder.Click(close, 0.4);
        await recorder.Until(() => !recorder.FindAll<SettingsView>().Any(view => view.IsVisible), "Settings to close");
    }

    private static TextBlock GuideAgentsHeading(SettingsView settings, string text) => Descendants<TextBlock>(settings).First(block => block.IsVisible && block.Text == text);

    /// <summary>Scrolls the settings page so <paramref name="element"/> sits <paramref name="top"/> below the top of its view.</summary>
    private static void GuideAgentsScrollTo(SettingsView settings, FrameworkElement element, double top)
    {
        var viewer = Descendants<ScrollViewer>(settings).First(viewer => viewer.IsVisible && viewer.IsAncestorOf(element));
        var at = element.TranslatePoint(new Point(0, 0), viewer).Y + viewer.VerticalOffset;
        viewer.ScrollToVerticalOffset(Math.Max(0, at - top));
        viewer.UpdateLayout();
    }

    private static FrameworkElement GuideAgentsRowOf(ItemsControl rows, AgentItemViewModel item) =>
        (FrameworkElement)rows.ItemContainerGenerator.ContainerFromItem(item);

    /// <summary>The settings group an element is in.</summary>
    private static FrameworkElement GuideAgentsRowAfter(SettingsView settings, FrameworkElement element) => GuideAncestor<Border>(element);

    /// <summary>The smallest part of the window that holds the elements, with a margin.</summary>
    private static Rect GuideAgentsArea(GuideStage stage, double margin, params FrameworkElement[] elements)
    {
        var root = (UIElement)stage.Window.Content;
        var area = elements.Select(element => new Rect(element.TranslatePoint(new Point(0, 0), root), new Size(element.ActualWidth, element.ActualHeight))).Aggregate(Rect.Union);
        area.Inflate(margin, margin);
        return Rect.Intersect(area, new Rect(0, 0, GuideRecorder.Width, GuideRecorder.Height));
    }

    /// <summary>A switch on the settings page, found by the name written on it.</summary>
    private static CheckBox GuideAgentsToggle(DependencyObject settings, string name) =>
        Descendants<CheckBox>(settings).First(box => box.IsVisible && Descendants<TextBlock>(box).Any(text => text.Text == name));

    /// <summary>The pane's toolbar down to the first lines of the session's terminal, where its output is.</summary>
    private static Rect GuideAgentsSessionArea(GuideStage stage, AgentsPane pane, FrameworkElement toolbarButton, FrameworkElement terminal)
    {
        var root = (UIElement)stage.Window.Content;
        var left = pane.TranslatePoint(new Point(0, 0), root);
        var top = toolbarButton.TranslatePoint(new Point(0, 0), root).Y - 12;
        var bottom = terminal.TranslatePoint(new Point(0, 0), root).Y + 200;
        return Rect.Intersect(new Rect(left.X, top, pane.ActualWidth, bottom - top), new Rect(0, 0, GuideRecorder.Width, GuideRecorder.Height));
    }

    private static async Task<GuideTerminalPicture> GuideAgentsTerminalAsync(GuideRecorder recorder, AgentsPane pane, string waitFor)
    {
        var surface = await GuideAgentsUntilAsync(() => Descendants<TerminalSurface>(pane).FirstOrDefault(surface => surface.IsVisible && surface.Content is WebView2 { CoreWebView2: not null }), "the terminal");
        var picture = new GuideTerminalPicture(surface);
        await picture.RefreshAsync(waitFor);
        return picture;
    }

    private static async Task<T> GuideAgentsUntilAsync<T>(Func<T?> find, string what, double seconds = 60) where T : class
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (find() is { } found) return found;
            if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s for {what}.");
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// The terminal is a browser in a window of its own, which the recorder cannot draw. This takes a picture through the
    /// browser itself, at twice its size, and lays it over the terminal in a pop-up, which the recorder does draw.
    /// </summary>
    private sealed class GuideTerminalPicture : IDisposable
    {
        private const string BufferScript = "(() => { const b = terminal.buffer.active; let s = ''; for (let i = 0; i < b.length; i++) { const l = b.getLine(i); if (l) s += l.translateToString(true) + '\\n'; } return s; })()";
        private readonly TerminalSurface _surface;
        public TerminalSurface Surface => _surface;
        private readonly Image _image = new() { Stretch = Stretch.Fill };
        private readonly Popup _popup;

        public GuideTerminalPicture(TerminalSurface surface)
        {
            _surface = surface;
            _popup = new Popup { PlacementTarget = surface, Placement = PlacementMode.Relative, AllowsTransparency = false, PopupAnimation = PopupAnimation.None, Child = _image };
        }

        public async Task RefreshAsync(string text, double seconds = 30)
        {
            var core = ((WebView2)_surface.Content).CoreWebView2;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var shown = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(BufferScript)) ?? "";
                if (shown.Contains(text, StringComparison.Ordinal)) break;
                if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"The terminal did not show '{text}'. It ends with:\n{string.Join('\n', shown.TrimEnd().Split('\n').TakeLast(15))}");
                await Task.Delay(100);
            }
            await core.ExecuteScriptAsync("terminal.options.cursorBlink = false");
            await Task.Delay(300);
            await core.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", """{"width":0,"height":0,"deviceScaleFactor":2,"mobile":false}""");
            await Task.Delay(500);
            var shot = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", """{"format":"png"}""");
            await core.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
            using var document = JsonDocument.Parse(shot);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(Convert.FromBase64String(document.RootElement.GetProperty("data").GetString()!));
            bitmap.EndInit();
            bitmap.Freeze();
            _image.Source = bitmap;
            _image.Width = _surface.ActualWidth;
            _image.Height = _surface.ActualHeight;
            _popup.IsOpen = true;
            await Idle();
        }

        public void Dispose() => _popup.IsOpen = false;
    }

    /// <summary>Opens a menu of the window's menu bar and chooses one of its items.</summary>
    private static async Task GuideMenuPathAsync(GuideRecorder recorder, string menu, params string[] path)
    {
        var top = recorder.Find<MenuItem>(entry => entry.Header as string == menu);
        recorder.Focus(top, 60);
        await recorder.Click(top, 0.5);
        foreach (var submenu in path[..^1])
        {
            var opened = recorder.Find<MenuItem>(entry => entry.Header as string == submenu && entry.IsVisible);
            recorder.Focus(30, top, opened);
            await recorder.Click(opened, () => { opened.IsSubmenuOpen = true; GuidePump(400); }, 0.4);
        }
        var item = path[^1];
        var entry = recorder.Find<MenuItem>(entry => entry.Header as string == item);
        recorder.Focus(30, top, entry);
        await recorder.Hold(0.6);
        await recorder.Click(entry, () => { GuideInvoke(entry, wait: 0); top.IsSubmenuOpen = false; GuidePump(400); }, 0.3);
        recorder.Focus((Rect?)null);
    }
}
