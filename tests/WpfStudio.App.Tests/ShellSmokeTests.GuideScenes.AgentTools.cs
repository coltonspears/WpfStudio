using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock;
using AvalonDock.Layout;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Views.Shell;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's walkthrough of an agent using WpfStudio's MCP tools; see ShellSmokeTests.GuideScenes.cs for the shared helpers.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> AgentToolsGuideScenes() => new()
    {
        ["agent-tools"] = RecordAgentToolsAsync,
    };

    /// <summary>Starts the stand-in agent's script with PowerShell 7 where it is installed, and with Windows PowerShell otherwise.</summary>
    private const string GuideToolsAgentShim = """
        @echo off
        title Practice agent
        where /q pwsh
        if %errorlevel%==0 (pwsh -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0practice-agent.ps1") else (powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0practice-agent.ps1")
        """;

    /// <summary>
    /// The stand-in agent: real calls to WpfStudio's MCP server, with the address and token its session gets, for one task
    /// written into it, one call each time Enter is pressed so each can be watched landing in the IDE. It never prints the token.
    /// </summary>
    private const string GuideToolsAgentScript = """
        # Practice agent: a stand-in for a coding agent. It makes the calls an agent would make for one task, one call each
        # time Enter is pressed, so that each can be watched in WpfStudio. It never prints the token.
        $ErrorActionPreference = 'Stop'
        $esc = [char]27
        function Dim([string]$text) { "$esc[90m$text$esc[0m" }
        function Tool([string]$text) { "$esc[96m$text$esc[0m" }
        function Good([string]$text) { "$esc[92m$text$esc[0m" }
        function Bad([string]$text) { "$esc[91m$text$esc[0m" }
        Write-Host "Practice agent: a stand-in that calls WpfStudio's tools from a script."
        Write-Host ""
        $url = $env:WPFSTUDIO_MCP_URL
        $token = $env:WPFSTUDIO_MCP_TOKEN
        if (-not $url -or -not $token) {
            Write-Host "WpfStudio's tools: not connected. Turn on the MCP server, then start a new session."
            while ($true) { $null = [Console]::ReadLine() }
        }
        Add-Type -AssemblyName System.Net.Http
        $http = [System.Net.Http.HttpClient]::new()
        $http.Timeout = [TimeSpan]::FromMinutes(15)
        $script:id = 0
        $meta = @{
            'io.modelcontextprotocol/protocolVersion' = '2026-07-28'
            'io.modelcontextprotocol/clientInfo' = @{ name = 'practice-agent'; version = '1.0' }
            'io.modelcontextprotocol/clientCapabilities' = @{}
        }

        function Invoke-Mcp([string]$method, [hashtable]$params) {
            $script:id++
            $params['_meta'] = $meta
            $body = @{ jsonrpc = '2.0'; id = $script:id; method = $method; params = $params } | ConvertTo-Json -Depth 20 -Compress
            $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $url)
            $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $token)
            $request.Headers.Accept.ParseAdd('application/json')
            $request.Headers.Accept.ParseAdd('text/event-stream')
            # The 2026-07-28 revision repeats the method, and a tool call's tool, in headers.
            $request.Headers.Add('MCP-Protocol-Version', '2026-07-28')
            $request.Headers.Add('Mcp-Method', $method)
            if ($method -eq 'tools/call') { $request.Headers.Add('Mcp-Name', $params.name) }
            $request.Content = [System.Net.Http.StringContent]::new($body, [Text.Encoding]::UTF8, 'application/json')
            $response = $http.SendAsync($request).GetAwaiter().GetResult()
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            if (-not $response.IsSuccessStatusCode) { throw "HTTP $([int]$response.StatusCode): $text" }
            $message = $null
            foreach ($line in $text -split "`n") {
                if ($line.StartsWith('data:')) {
                    $candidate = $line.Substring(5).Trim() | ConvertFrom-Json
                    if ($candidate.id -eq $script:id) { $message = $candidate }
                }
            }
            if ($null -eq $message) { $message = $text | ConvertFrom-Json }
            if ($message.error) { throw $message.error.message }
            $message.result
        }

        function Invoke-Tool([string]$name, [hashtable]$arguments) {
            $result = Invoke-Mcp 'tools/call' @{ name = $name; arguments = $arguments }
            $text = ($result.content | Where-Object { $_.type -eq 'text' } | Select-Object -First 1).text
            if ($result.isError) { throw $text }
            if ($null -ne $result.structuredContent) { return $result.structuredContent }
            $text | ConvertFrom-Json
        }

        function Line([string]$text) { Write-Host ('    ' + $text) }
        function Clip([string]$text, [int]$width) { $t = $text.Trim(); if ($t.Length -le $width) { $t } else { $t.Substring(0, $width - 3) + '...' } }
        function Wrap([string]$text, [int]$width) {
            $lines = @()
            $current = ''
            foreach ($word in $text.Trim() -split '\s+') {
                if ($current.Length -gt 0 -and $current.Length + 1 + $word.Length -gt $width) { $lines += $current; $current = $word }
                elseif ($current.Length -gt 0) { $current += ' ' + $word }
                else { $current = $word }
            }
            if ($current) { $lines += $current }
            $lines
        }
        function Short([string]$path) {
            $here = (Get-Location).Path.TrimEnd('\') + '\'
            if ($path.StartsWith($here, [StringComparison]::OrdinalIgnoreCase)) { $path.Substring($here.Length) } else { Split-Path $path -Leaf }
        }
        $total = 7
        function Step([int]$number, [string]$name, [string]$arguments, [scriptblock]$work) {
            Write-Host ''
            Write-Host ('[{0}] {1} {2}' -f $number, (Tool $name), (Dim $arguments))
            try { & $work } catch { Line (Bad $_.Exception.Message) }
            if ($number -lt $total) {
                Write-Host (Dim ('    (Enter: call {0} of {1})' -f ($number + 1), $total))
                $null = [Console]::ReadLine()
            }
        }

        $tools = @()
        $cursor = $null
        do {
            $params = @{}
            if ($cursor) { $params.cursor = $cursor }
            $page = Invoke-Mcp 'tools/list' $params
            $tools += $page.tools
            $cursor = $page.nextCursor
        } while ($cursor)
        Write-Host ("Connected to WpfStudio at {0}: {1} tools." -f $url, $tools.Count)
        Write-Host ''
        [Console]::Write('Task> ')
        $null = [Console]::ReadLine()

        $symbol = 'CounterViewModel.Count'
        $newName = 'OpenOrders'
        $here = (Get-Location).Path
        Step 1 'code_references' "symbol: $symbol" {
            $found = Invoke-Tool 'code_references' @{ symbol = $symbol }
            Line ('{0} uses in {1} files, in C# and XAML:' -f $found.total, $found.files)
            foreach ($file in $found.byFile) {
                foreach ($row in $file.references) { Line ('  {0,-19} {1,3}  {2}' -f (Short $file.path), $row.line, (Clip $row.text 54)) }
            }
        }
        Step 2 'code_rename' "symbol: $symbol, newName: $newName" {
            $plan = Invoke-Tool 'code_rename' @{ symbol = $symbol; newName = $newName }
            Line ('The plan: {0} edits in {1} files. Nothing has changed yet.' -f $plan.edits, $plan.files)
            foreach ($change in $plan.changes) { Line ('  {0,-19} {1} edits' -f (Short $change.path), $change.edits) }
            foreach ($warning in @($plan.warnings)) { if ($warning) { foreach ($part in (Wrap $warning 70)) { Line ('  ' + $part) } } }
        }
        Step 3 'code_rename' "symbol: $symbol, newName: $newName, apply: true" {
            Line 'Waiting for your answer in the change review...'
            $done = Invoke-Tool 'code_rename' @{ symbol = $symbol; newName = $newName; apply = $true }
            if ($done.applied) {
                $saved = @($done.changes | Where-Object { $_.saved }).Count
                Line (Good ('Accepted: {0} files renamed and {1} saved.' -f $done.files, $saved))
            }
            else { Line 'Declined in the change review: nothing was changed.' }
        }
        Step 4 'problems_list' 'severity: error' {
            $problems = Invoke-Tool 'problems_list' @{ severity = 'error' }
            if ($problems.errors -eq 0 -and $problems.analysisComplete) { Line (Good 'No errors, and analysis is complete: it compiles, with no build.') }
            elseif ($problems.errors -eq 0) { Line 'No errors so far; analysis is still running.' }
            else {
                Line (Bad ('{0} errors:' -f $problems.errors))
                foreach ($row in $problems.problems) { Line ('  {0} {1}: {2}' -f (Short $row.path), $row.line, (Clip $row.message 50)) }
            }
        }
        Step 5 'tests_run' 'all tests' {
            Line 'Running them in the Tests pane...'
            $run = Invoke-Tool 'tests_run' @{}
            $summary = '{0} passed, {1} failed in {2:N1} s.' -f $run.passed, $run.failed, $run.durationSeconds
            if ($run.failed -eq 0 -and $run.passed -gt 0) { Line (Good $summary) } else { Line (Bad $summary) }
            foreach ($failure in @($run.failures)) { if ($failure) { Line ('  {0}.{1}: {2}' -f $failure.className, $failure.method, (Clip $failure.message 40)) } }
            foreach ($problem in @($run.buildErrors)) { if ($problem) { Line ('  ' + (Clip $problem.message 66)) } }
        }
        $model = Join-Path $here 'CounterViewModel.cs'
        $line = (Select-String -Path $model -Pattern "$newName++" -SimpleMatch | Select-Object -First 1).LineNumber
        Step 6 'debug_set_breakpoint' "path: CounterViewModel.cs, line: $line" {
            $set = Invoke-Tool 'debug_set_breakpoint' @{ path = $model; line = $line }
            Line ('A breakpoint on line {0} of CounterViewModel.cs, where Increment adds an order.' -f $set.breakpoint.line)
        }
        Step 7 'studio_open_file' "path: CounterViewModel.cs, line: $line" {
            $shown = Invoke-Tool 'studio_open_file' @{ path = $model; line = $line }
            Line $shown.message
        }
        Write-Host ''
        Write-Host (Good 'Done: 7 calls. WpfStudio lists them under Recent activity.')
        while ($true) { $null = [Console]::ReadLine() }
        """;

    private const string GuideToolsTask = "Rename Count to OpenOrders, then run the tests.";

    private static async Task RecordAgentToolsAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        // Off camera: the practice project restored and loaded, so the language service knows the view model's generated
        // members, with the stand-in agent added as the default and its script beside its batch file.
        var (view, _) = await XamlPracticeAsync(stage);
        // Only the view model is open to begin with: the rename opens MainWindow.xaml to change it.
        await shell.CloseDocumentAsync(view, discardChanges: true);
        var agents = await GuideAgentsStageAsync(stage, withPracticeAgent: true);
        var tools = Path.Combine(stage.Practice, "tools");
        await File.WriteAllTextAsync(Path.Combine(tools, GuideAgentCommand + ".cmd"), GuideToolsAgentShim.ReplaceLineEndings("\r\n") + "\r\n");
        await File.WriteAllTextAsync(Path.Combine(tools, GuideAgentCommand + ".ps1"), GuideToolsAgentScript.ReplaceLineEndings("\r\n") + "\r\n");
        var mcp = shell.Agents;
        var services = (WpfStudio.App.Services.AgentServices)typeof(WpfStudio.App.ViewModels.ShellViewModel).GetField("_agents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shell)!;
        if (services.Server.Token.Length == 0) await services.Server.InitializeAsync();
        await Idle();
        if (mcp.IsEnabled) { mcp.IsEnabled = false; await GuideWaitAsync(() => !mcp.IsRunning, "the MCP server to stop"); }
        static bool Taken(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == port);
        if (Taken(mcp.Port)) mcp.Port = Enumerable.Range(47632, 40).First(port => !Taken(port));
        mcp.AllowControl = true;
        mcp.AllowBuild = mcp.AllowLaunch = mcp.AllowSaveDocuments = false;
        mcp.SelectedClient = 0;
        mcp.ClearActivityCommand.Execute(null);
        var model = Path.Combine(stage.Practice, "OrderDesk", "CounterViewModel.cs");
        await shell.OpenDocumentAsync(model);
        await Idle();
        using var layout = GuideToolsLayout(stage);
        await shell.OpenAgentsCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => recorder.FindAll<AgentsPane>().Any(pane => pane.IsVisible && pane.ActualWidth > 200), "the Agents pane");
        var pane = recorder.Find<AgentsPane>(pane => pane.IsVisible);
        var editor = GuideToolsEditor(stage);
        agents.Status = "";
        shell.Status = "Ready";
        await Idle();

        recorder.Beat("Watch an agent use WpfStudio's tools",
            "Watch an agent use WpfStudio's tools. Connected to the MCP server, an agent finds code, renames it, checks it and tests it through the IDE, and each step shows up where you work.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Agents › MCP server, and turn on Run the MCP server.",
            "Choose Tools, then Agents, then MCP server, and turn the server on. It listens on this computer only, and every request needs its token.");
        var settings = await GuideAgentsSettingsAsync(stage, recorder, "MCP server…");
        var heading = GuideAgentsHeading(settings, "SERVER");
        GuideAgentsScrollTo(settings, heading, 70);
        var run = GuideRecorder.Named<CheckBox>(settings, "Run the MCP server");
        var address = GuideRecorder.Named<TextBox>(settings, "MCP server address");
        recorder.Focus(GuideAgentsArea(stage, 24, heading, run, address));
        await recorder.Hold(1);
        await recorder.Click(run);
        await recorder.Until(() => mcp.IsRunning, "the MCP server to start");
        await recorder.Hold(1.2);

        recorder.Beat("This task runs the tests: allow Build and test, and let agents save what they change.",
            "This task ends with the tests, so allow Build and test. Let agents save open documents too, so a rename is written to disk before the tests build it.");
        await GuideAgentsPageAsync(stage, recorder, settings, WpfStudio.App.ViewModels.ShellViewModel.McpAccessPage);
        var may = GuideAgentsHeading(settings, "WHAT AN AGENT MAY DO");
        GuideAgentsScrollTo(settings, may, 60);
        var save = GuideAgentsToggle(settings, "Agents may save open documents");
        var build = GuideAgentsToggle(settings, "Build and test");
        recorder.Focus(GuideAgentsArea(stage, 20, may, GuideAgentsToggle(settings, "Start programs")));
        await recorder.Hold(1);
        await recorder.Click(save);
        await recorder.Until(() => mcp.AllowSaveDocuments, "saving to be allowed");
        await recorder.Click(build);
        await recorder.Until(() => mcp.AllowBuild && mcp.IsRunning, "Build and test to be allowed");
        await recorder.Hold(1.5);

        recorder.Beat("Close Settings, and choose New session: the agent gets the server's address and token.",
            "Close Settings, and choose New session in the Agents pane. The session gets the server's address and token, so the agent connects at once and lists the tools it may use. This one is a stand-in that makes one real call each time you press Enter.");
        await GuideAgentsCloseSettingsAsync(stage, recorder);
        var newSession = Descendants<Button>(pane).First(button => button.Command == agents.NewSessionCommand);
        var connection = Descendants<TextBlock>(pane).First(text => text.Text == agents.ConnectionText);
        recorder.Focus(GuideAgentsArea(stage, 30, (FrameworkElement)VisualTreeHelper.GetParent(connection), newSession));
        await recorder.Hold(1.2);
        await recorder.Click(newSession, 0.4);
        await recorder.Until(() => agents.SelectedSession is { IsRunning: true }, "the session to start");
        var session = agents.SelectedSession!;
        var terminal = await GuideAgentsTerminalAsync(recorder, pane, "Practice agent");
        await terminal.RefreshAsync("Task>", 90);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(3);

        recorder.Beat("Give it the task. code_references finds every use of Count, in C# and in XAML.",
            "Give it the task: rename Count to OpenOrders, then run the tests. First it asks where Count is used. The language service answers with every use, the binding in MainWindow dot zammel included.");
        await session.Process!.WriteAsync(GuideToolsTask);
        await terminal.RefreshAsync(GuideToolsTask);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(1.2);
        await GuideToolsNextAsync(session, terminal, 2);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(3.5);

        recorder.Beat("code_rename without apply returns the plan: the files, and the edits in each.",
            "Next it asks for a rename plan. Nothing changes yet: the plan lists the files and how many edits each one gets.");
        await GuideToolsNextAsync(session, terminal, 3);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(3);

        recorder.Beat("With apply, the IDE's change review opens, and nothing changes until you accept.",
            "Then it asks to make the rename. WpfStudio opens its own change review, and the call waits for you. Check each file, the binding in MainWindow dot zammel included, and choose Apply changes: the editor shows the renamed binding.");
        await session.Process!.WriteAsync("\r");
        await terminal.RefreshAsync("Waiting for your answer");
        await GuideWaitAsync(() => shell.ChangeReview.IsOpen, "the change review");
        // The terminal's picture is a pop-up, which would sit over the review.
        terminal.Dispose();
        var review = recorder.Find<ChangeReviewOverlay>(overlay => overlay.IsVisible);
        var card = GuideRecorder.Named<Border>(review, "Change review");
        recorder.Focus(card, 12);
        await recorder.Hold(1.5);
        var files = GuideRecorder.Named<ListBox>(review, "Changed files");
        var xaml = shell.ChangeReview.Files.FirstOrDefault(file => file.Name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase));
        if (xaml is not null)
        {
            await Idle();
            var row = (FrameworkElement)files.ItemContainerGenerator.ContainerFromItem(xaml);
            await recorder.Click(row, () => shell.ChangeReview.SelectedFile = xaml, 2.5);
        }
        var apply = Descendants<Button>(review).First(button => button.IsVisible && button.Command == shell.ChangeReview.AcceptCommand);
        await recorder.Click(apply, 0.4);
        await GuideWaitAsync(() => !shell.ChangeReview.IsOpen, "the change review to close");
        terminal = new GuideTerminalPicture(terminal.Surface);
        await terminal.RefreshAsync("(Enter: call 4 of 7)");
        await GuideWaitAsync(() => shell.ActiveDocument?.State.Path?.EndsWith("MainWindow.xaml", StringComparison.OrdinalIgnoreCase) == true, "MainWindow.xaml");
        await Idle();
        editor = GuideToolsEditor(stage);
        recorder.Focus(GuideToolsUnion(GuideToolsEditorArea(stage, editor), await GuideToolsOutputAsync(stage, pane, newSession, terminal)));
        await recorder.Hold(3);

        recorder.Beat("problems_list: no errors. The language service checked the change, with no build.",
            "It checks its work in the Problems list. The language service has already analysed the change, files that are not open included, so the agent knows it compiles without building anything.");
        await GuideToolsNextAsync(session, terminal, 5);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(3);

        recorder.Beat("tests_run runs them in the Tests pane, where you watch the same run.",
            "Then it runs the tests. They run in the Tests pane, where you can watch them, and the agent gets the totals and any failures.");
        var tests = shell.Tests;
        await session.Process!.WriteAsync("\r");
        await terminal.RefreshAsync("Running them in the Tests pane");
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(0.8);
        await GuideWaitAsync(() => tests.IsRunning, "the test run to start", 120);
        // The pane comes forward for the run: the terminal moves with it, and its picture is taken again once it has.
        await recorder.Until(() => recorder.FindAll<TestsPane>().Any(view => view.IsVisible), "the Tests pane", 60);
        terminal.Dispose();
        var testsPane = recorder.Find<TestsPane>(view => view.IsVisible);
        recorder.Focus(testsPane, 8);
        await recorder.Until(() => !tests.IsRunning, "the test run", 300);
        terminal = new GuideTerminalPicture(terminal.Surface);
        await terminal.RefreshAsync("(Enter: call 6 of 7)", 120);
        recorder.Focus(GuideToolsUnion(GuideToolsBounds(stage, testsPane), await GuideToolsOutputAsync(stage, pane, newSession, terminal)));
        await recorder.Hold(3);

        recorder.Beat("debug_set_breakpoint sets a breakpoint in the code it changed, as you would.",
            "It can use the debugger too. Here it sets a breakpoint on the line where Increment adds an order, just as you would set one yourself.");
        await GuideToolsNextAsync(session, terminal, 7);
        recorder.Focus(await GuideToolsOutputAsync(stage, pane, newSession, terminal));
        await recorder.Hold(3);

        recorder.Beat("studio_open_file brings a file and line in front of you: here, the new breakpoint.",
            "Then it brings CounterViewModel dot C S in front of you, at that line. The breakpoint shows in the editor like one of your own.");
        await session.Process!.WriteAsync("\r");
        await terminal.RefreshAsync("Done: 7 calls");
        await GuideWaitAsync(() => shell.ActiveDocument?.State.Path?.EndsWith("CounterViewModel.cs", StringComparison.OrdinalIgnoreCase) == true, "CounterViewModel.cs");
        await Idle();
        editor = GuideToolsEditor(stage);
        recorder.Focus(GuideToolsUnion(GuideToolsEditorArea(stage, editor), await GuideToolsOutputAsync(stage, pane, newSession, terminal)));
        await recorder.Hold(3.5);

        recorder.Beat("Tools › Agents › Activity lists every call: the tool, the client and how long it took.",
            "Every call is listed under Tools, Agents, Activity: the tool, the client that made it, and how long it took, with the error whenever one failed.");
        terminal.Dispose();
        settings = await GuideAgentsSettingsAsync(stage, recorder, "Activity…");
        var recent = GuideAgentsHeading(settings, "RECENT ACTIVITY");
        GuideAgentsScrollTo(settings, recent, 60);
        await Idle();
        var list = Descendants<ItemsControl>(settings).First(control => control.IsVisible && ReferenceEquals(control.ItemsSource, mcp.Activity));
        recorder.Focus(GuideAgentsArea(stage, 20, recent, list));
        await recorder.Hold(4);

        recorder.Beat("When the task is done, turn the server off.",
            "When the task is done, turn the server off. Nothing can reach WpfStudio's tools until you turn it on again.");
        await GuideAgentsPageAsync(stage, recorder, settings, WpfStudio.App.ViewModels.ShellViewModel.McpServerPage);
        GuideAgentsScrollTo(settings, heading, 70);
        recorder.Focus(GuideAgentsArea(stage, 24, heading, run, address));
        await recorder.Hold(0.8);
        await recorder.Click(run);
        await recorder.Until(() => !mcp.IsRunning, "the MCP server to stop");
        await recorder.Hold(1.5);

        // Off camera: Settings closes, the session ends and the levels go back to their defaults.
        shell.CloseSettingsCommand.Execute(null);
        await agents.CloseCommand.ExecuteAsync(session);
        mcp.AllowBuild = mcp.AllowSaveDocuments = false;
        mcp.ClearActivityCommand.Execute(null);
        agents.Status = "";
        await Idle();
    }

    /// <summary>Presses Enter in the stand-in's session, and takes the terminal's picture again once the call has answered.</summary>
    private static async Task GuideToolsNextAsync(AgentSessionViewModel session, GuideTerminalPicture terminal, int next)
    {
        await session.Process!.WriteAsync("\r");
        await terminal.RefreshAsync($"(Enter: call {next} of 7)", 120);
    }

    /// <summary>
    /// The pane's toolbar and the terminal's lines down to the one the cursor is on, at most the last <paramref name="lines"/> of them,
    /// so the frame follows the agent's output as it grows.
    /// </summary>
    private static async Task<Rect> GuideToolsOutputAsync(GuideStage stage, AgentsPane pane, FrameworkElement toolbarButton, GuideTerminalPicture terminal, int lines = 20)
    {
        var core = ((WebView2)terminal.Surface.Content).CoreWebView2;
        var shape = JsonSerializer.Deserialize<double[]>(await core.ExecuteScriptAsync("[terminal.buffer.active.cursorY, terminal.rows]"))!;
        var root = (UIElement)stage.Window.Content;
        var surface = terminal.Surface;
        var top = surface.TranslatePoint(new Point(0, 0), root).Y;
        var row = surface.ActualHeight / Math.Max(1, shape[1]);
        var bottom = top + row * (shape[0] + 1.5);
        var first = Math.Max(top, bottom - row * lines);
        var left = pane.TranslatePoint(new Point(0, 0), root).X;
        var header = toolbarButton.TranslatePoint(new Point(0, 0), root).Y - 12;
        var area = first - header < row * 6 ? new Rect(left, header, pane.ActualWidth, bottom - header) : new Rect(left, first - 8, pane.ActualWidth, bottom - first + 16);
        return Rect.Intersect(area, new Rect(0, 0, GuideRecorder.Width, GuideRecorder.Height));
    }

    private static EditorSurface GuideToolsEditor(GuideStage stage) =>
        Descendants<EditorSurface>(stage.Window).Single(surface => surface.IsVisible && ReferenceEquals(surface.ViewModel, stage.Shell.ActiveDocument));

    /// <summary>The editor from its first line to its last one in view.</summary>
    private static Rect GuideToolsEditorArea(GuideStage stage, EditorSurface editor)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var lines = view.VisualLines;
        var last = Math.Min(editor.Document.LineCount, lines.Count == 0 ? 1 : lines[^1].LastDocumentLine.LineNumber);
        var first = lines.Count == 0 ? 1 : lines[0].FirstDocumentLine.LineNumber;
        var area = XamlLines(stage, editor, first, last);
        var bounds = GuideToolsBounds(stage, editor);
        return new Rect(bounds.Left, Math.Max(bounds.Top, area.Top - 8), bounds.Width, Math.Min(bounds.Bottom, area.Bottom + 8) - Math.Max(bounds.Top, area.Top - 8));
    }

    private static Rect GuideToolsBounds(GuideStage stage, FrameworkElement element) =>
        new(element.TranslatePoint(new Point(0, 0), (UIElement)stage.Window.Content), new Size(element.ActualWidth, element.ActualHeight));

    private static Rect GuideToolsUnion(Rect first, Rect second) => Rect.Union(first, second);

    /// <summary>
    /// A wide Agents pane beside the editor, the Solution Explorer out of the way, and the Problems pane below, until disposed.
    /// </summary>
    private static IDisposable GuideToolsLayout(GuideStage stage)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var anchorables = manager.Layout.Descendents().OfType<LayoutAnchorable>().ToList();
        var agents = anchorables.Single(item => item.ContentId == "Agents");
        if (agents.IsAutoHidden) agents.ToggleAutoHide();
        var side = (LayoutAnchorablePane)agents.Parent;
        var width = side.DockWidth;
        side.DockWidth = new GridLength(720);
        // Auto-hiding one anchorable takes its whole pane, File Groups included, to the window's edge.
        var hidden = anchorables.Where(item => item.ContentId is "Explorer" && item.IsVisible && !item.IsAutoHidden).ToList();
        foreach (var item in hidden) item.ToggleAutoHide();
        var problems = anchorables.Single(item => item.ContentId == "Problems");
        if (problems.IsAutoHidden) problems.ToggleAutoHide();
        problems.IsSelected = true;
        var bottom = (LayoutAnchorablePane)problems.Parent;
        var height = bottom.DockHeight;
        bottom.DockHeight = new GridLength(200);
        return new GuideUndo(() =>
        {
            side.DockWidth = width;
            bottom.DockHeight = height;
            foreach (var item in hidden.Where(item => item.IsAutoHidden)) item.ToggleAutoHide();
        });
    }
}
