using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;

namespace WpfStudio.Runtime.Debugging;

public sealed partial class DebuggerViewModel : ObservableObject, IAsyncDisposable
{
    private readonly DebugSession session;
    private readonly IUiDispatcher dispatcher;
    private readonly IDebugAdapterProvider adapters;
    private readonly IMessenger messenger;
    private readonly DapClient client;
    private readonly BreakpointStore store;
    private readonly OutputBuffer output;
    private int threadId;
    private int stopVersion;
    /// <summary>The stops shown as a pause. Unlike <see cref="stopVersion"/> it leaves out the ones a hit count or a tracepoint resumes.</summary>
    private int pauses;
    private int watchRefresh;
    private int sessionEnds;
    private int applyingBreakpoints;
    private readonly List<DapBreakpoint> changesWhileApplying = [];
    public DebuggerViewModel(DebugSession session, IUiDispatcher dispatcher, IDebugAdapterProvider adapters, IMessenger messenger) : this(session, dispatcher, adapters, messenger, new BreakpointStore()) { }
    internal DebuggerViewModel(DebugSession session, IUiDispatcher dispatcher, IDebugAdapterProvider adapters, IMessenger messenger, BreakpointStore store)
    {
        this.session = session; this.dispatcher = dispatcher; this.adapters = adapters; this.messenger = messenger; this.store = store;
        client = new DapClient(session);
        output = new OutputBuffer(dispatcher, text => Output = text);
        if (adapters.Locate() is { } adapter) session.AdapterPath = adapter;
        session.EventReceived += OnDebugEvent;
        session.Configuring = ConfigureSessionAsync;
        ObserveFunctionBreakpoints();
        session.Output += output.Append;
        session.Error += OnError;
    }
    public string AdapterDescription => adapters.Description;
    public bool IsAdapterMissing => !File.Exists(session.AdapterPath);
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(InstallAdapterCommand))] public partial bool IsInstallingAdapter { get; set; }
    [ObservableProperty] public partial string AdapterStatus { get; set; } = "";
    private bool CanInstallAdapter() => !IsInstallingAdapter;
    [RelayCommand(CanExecute = nameof(CanInstallAdapter))] private async Task InstallAdapterAsync()
    {
        IsInstallingAdapter = true; Error = "";
        try
        {
            session.AdapterPath = await adapters.InstallAsync(new Progress<string>(message => AdapterStatus = message), CancellationToken.None);
            AdapterStatus = "Installed " + AdapterDescription;
            Status = "Ready · .NET 8–10 managed debugging";
        }
        catch (Exception ex) { AdapterStatus = ""; Error = "Debugger installation failed: " + ex.Message; }
        finally { IsInstallingAdapter = false; OnPropertyChanged(nameof(IsAdapterMissing)); }
    }
    /// <summary>True when the adapter is present, installing it first if the user agrees.</summary>
    public async Task<bool> EnsureAdapterAsync(Func<Task<bool>> confirm)
    {
        if (!IsAdapterMissing) return true;
        if (!await confirm()) return false;
        await InstallAdapterAsync();
        return !IsAdapterMissing;
    }
    public ObservableCollection<BreakpointViewModel> Breakpoints => store.Breakpoints;
    public ObservableCollection<DebugThread> Threads { get; } = [];
    public ObservableCollection<DebugFrame> Frames { get; } = [];
    public ObservableCollection<DebugVariableViewModel> Locals { get; } = [];
    public ObservableCollection<DebugVariableViewModel> Watches { get; } = [];
    [ObservableProperty] public partial string Status { get; set; } = "Ready · .NET 8–10 managed debugging";
    [ObservableProperty] public partial string Error { get; set; } = "";
    [ObservableProperty] public partial string Output { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ExceptionText))] public partial string ExceptionDetails { get; set; } = "";
    [ObservableProperty] public partial int AttachProcessId { get; set; }
    [ObservableProperty] public partial string WatchExpression { get; set; } = "";
    [ObservableProperty] public partial bool BreakOnThrown { get; set; }
    /// <summary>Stop and step in the solution's own code only. Like the two below, it applies to programs this launches; an attach keeps the adapter's defaults.</summary>
    [ObservableProperty] public partial bool JustMyCode { get; set; } = true;
    /// <summary>Step over properties and operators instead of into them.</summary>
    [ObservableProperty] public partial bool StepFiltering { get; set; } = true;
    [ObservableProperty] public partial bool StopAtEntry { get; set; }
    public DebugLaunchOptions LaunchOptions => new(JustMyCode, StepFiltering, StopAtEntry);
    /// <summary>The assemblies the debuggee has loaded, matching <see cref="ModuleFilter"/>. They stay listed after the session ends, until the next one starts.</summary>
    public ObservableCollection<DebugModule> Modules { get; } = [];
    private readonly List<DebugModule> allModules = [];
    [ObservableProperty] public partial string ModuleFilter { get; set; } = "";
    partial void OnModuleFilterChanged(string value) { Modules.Clear(); foreach (var module in allModules.Where(MatchesModuleFilter)) Modules.Add(module); OnPropertyChanged(nameof(ModuleSummary)); }
    public string ModuleSummary => allModules.Count == 0 ? "Modules are listed while a program is being debugged."
        : $"{allModules.Count} module{(allModules.Count == 1 ? "" : "s")} · {allModules.Count(module => module.HasSymbols)} with symbols" + (Modules.Count < allModules.Count ? $" · {Modules.Count} shown" : "");
    [ObservableProperty] public partial DebugThread? SelectedThread { get; set; }
    [ObservableProperty] public partial DebugFrame? SelectedFrame { get; set; }
    [ObservableProperty] public partial BreakpointViewModel? SelectedBreakpoint { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDetach)), NotifyCanExecuteChangedFor(nameof(DetachCommand))]
    public partial bool IsActive { get; set; }
    public bool CanDetach => IsActive && session.CanDetach;

    /// <summary>
    /// The process that is debugged. Null while there is none.
    /// </summary>
    [ObservableProperty]
    public partial int? DebuggedProcessId { get; private set; }

    [ObservableProperty] public partial bool IsStopped { get; set; }

    /// <summary>
    /// Why the program stopped last, as the debug adapter says it, such as <c>breakpoint</c>, <c>step</c> or <c>exception</c>.
    /// </summary>
    public string StopReason { get; private set; } = "";

    partial void OnIsStoppedChanged(bool value)
    {
        messenger.Send(new DebuggerStateMessage(value));
        if (!value) HideLocalsOfRunningProgramAsync().Forget();
    }
    [ObservableProperty] public partial int SelectedTab { get; set; }
    partial void OnSelectedThreadChanged(DebugThread? value) { if (value is not null && IsStopped) { threadId = value.Id; _ = GuardAsync(RefreshFramesAsync); } }
    partial void OnSelectedFrameChanged(DebugFrame? value)
    {
        SelectStackRow(value);
        if (value is not null && IsStopped) _ = GuardAsync(() => RefreshFrameAsync(value));
    }
    partial void OnBreakOnThrownChanged(bool value) => ExceptionSettingsChanged();

    public async Task SetWorkspaceAsync(string workspacePath)
    {
        ResetWatchRows();
        await SaveFollowedNowAsync();
        try
        {
            await store.LoadAsync(workspacePath);
            foreach (var expression in store.WatchExpressions) Watches.Add(new DebugVariableViewModel(expression, "Run to evaluate", null, 0));
        }
        catch (Exception ex) when (ex is IOException or JsonException) { Error = "Could not load debug settings: " + ex.Message; }
        LoadExceptionSettings(store.ExceptionSettings);
        ClearPinnedCommand.NotifyCanExecuteChanged();
    }

    public async Task LaunchAsync(DebugLaunchConfiguration configuration, CancellationToken cancellationToken = default)
    {
        using var program = BeginProgram();
        Error = ""; ExceptionDetails = ""; Status = "Starting debugger…";
        store.ResetForSession(); ClearModules(); PrepareSessionStart();
        var ends = sessionEnds;
        try
        {
            await session.LaunchAsync(configuration, StartingBreakpoints(), BreakOnThrown, LaunchOptions, cancellationToken);
            await EnterRunningAsync(ends);
        }
        catch (Exception ex) { Error = ex.Message; Status = "Debug launch failed"; IsActive = false; throw; }
    }

    public async Task ToggleBreakpointAsync(string path, int line)
    {
        if (line < 1) return;
        path = Path.GetFullPath(path);
        store.Toggle(path, line, ProgramLineOf(path, line));
        await GuardAsync(async () => { await store.SaveAsync(); if (IsActive) await ApplyFileBreakpointsAsync(path); });
    }

    /// <summary>Running processes to attach to, by name; read when the attach options open and on Refresh.</summary>
    [ObservableProperty] public partial IReadOnlyList<AttachableProcess> Processes { get; private set; } = [];
    [ObservableProperty] public partial AttachableProcess? SelectedProcess { get; set; }
    /// <summary>True while the attach options are shown.</summary>
    [ObservableProperty] public partial bool IsAttachExpanded { get; set; }
    partial void OnIsAttachExpandedChanged(bool value) { if (value) _ = RefreshProcessesCommand.ExecuteAsync(null); }
    // The list and the ID box show the same process; an ID typed by hand that is not listed leaves nothing chosen.
    partial void OnSelectedProcessChanged(AttachableProcess? value) { if (value is not null) AttachProcessId = value.Id; }
    partial void OnAttachProcessIdChanged(int value) { if (SelectedProcess?.Id != value) SelectedProcess = Processes.FirstOrDefault(process => process.Id == value); }

    [RelayCommand] private Task RefreshProcessesAsync() => GuardAsync(async () =>
    {
        var processes = await Task.Run(AttachableProcess.List);
        Processes = processes;
        SelectedProcess = processes.FirstOrDefault(process => process.Id == AttachProcessId);
    });

    [RelayCommand] private Task AttachAsync() => GuardAsync(async () =>
    {
        if (IsAdapterMissing) { Error = "Install the debugger first: choose Install debugger above."; return; }
        await AttachToAsync(AttachProcessId);
    });
    /// <summary>Attaches to a running .NET process with the breakpoints set here. A failure is the caller's to report.</summary>
    public async Task AttachToAsync(int processId, CancellationToken cancellationToken = default)
    {
        using var program = BeginProgram();
        Status = "Attaching…";
        store.ResetForSession(); ClearModules(); PrepareSessionStart();
        var ends = sessionEnds;
        try { await session.AttachAsync(processId, StartingBreakpoints(), BreakOnThrown, cancellationToken); }
        catch { Status = "Not attached"; IsActive = false; throw; }

        // The program may have ended meanwhile.
        if (ends == sessionEnds)
        {
            DebuggedProcessId = processId;
        }

        await EnterRunningAsync(ends);
    }
    /// <summary>The adapter accepted the start, but a program that exits at once may already have ended the session, and nothing here may reopen it.</summary>
    private async Task EnterRunningAsync(int ends)
    {
        if (ends != sessionEnds) return;
        IsActive = true; if (!IsStopped) Status = "Running";
        try { foreach (var path in BreakpointFiles()) await ApplyFileBreakpointsAsync(path); await ApplyFunctionBreakpointsAsync(); }
        catch (Exception) when (ends != sessionEnds) { } // The session ending is why this failed, and the pane already says it ended.
    }
    [RelayCommand] private Task ContinueAsync() => GuardAsync(() => ResumeAsync("Running"));
    /// <summary>
    /// Continues the program and shows <paramref name="status"/>. The next pause, or the end of the session, can be handled
    /// before the adapter's answer to this is; the pane then already says where the program is, and keeps saying it.
    /// </summary>
    private async Task ResumeAsync(string status)
    {
        var (shown, ended) = (pauses, sessionEnds);
        await session.ContinueAsync(threadId);
        if (shown != pauses || ended != sessionEnds) return;
        IsStopped = false;
        Status = status;
    }
    [RelayCommand] private Task PauseAsync() => GuardAsync(() => session.PauseAsync(threadId));
    [RelayCommand] private Task StepOverAsync() => GuardAsync(() => session.StepAsync("next", threadId));
    [RelayCommand] private Task StepIntoAsync() => GuardAsync(() => session.StepAsync("stepIn", threadId));
    [RelayCommand] private Task StepOutAsync() => GuardAsync(() => session.StepAsync("stepOut", threadId));
    [RelayCommand] private Task StopAsync() => GuardAsync(async () => { await session.StopAsync(); EndSession(); });
    [RelayCommand(CanExecute = nameof(CanDetach))] private Task DetachAsync() => GuardAsync(async () => { await session.StopAsync(false); EndSession(); });
    [RelayCommand] private Task ApplyBreakpointsAsync() => GuardAsync(async () =>
    {
        await store.SaveAsync();
        if (IsActive) foreach (var path in store.Files) await ApplyFileBreakpointsAsync(path);
    });
    /// <summary>Removes the breakpoints given, as the list's selected rows are, or else the selected one.</summary>
    [RelayCommand]
    private Task RemoveBreakpointAsync(System.Collections.IList? selected) => GuardAsync(async () =>
    {
        var removed = Chosen(selected);
        foreach (var breakpoint in removed) Breakpoints.Remove(breakpoint);
        await SaveAndApplyAsync(removed);
    });

    /// <summary>Enables the breakpoints given, or disables them when all of them are enabled.</summary>
    [RelayCommand]
    private Task ToggleBreakpointsAsync(System.Collections.IList? selected) => GuardAsync(async () =>
    {
        var changed = Chosen(selected);
        var enabled = !changed.All(breakpoint => breakpoint.Enabled);
        foreach (var breakpoint in changed) breakpoint.Enabled = enabled;
        await SaveAndApplyAsync(changed);
    });

    // A copy: removing a row changes what is selected.
    private List<BreakpointViewModel> Chosen(System.Collections.IList? selected) =>
        selected is { Count: > 0 } ? [.. selected.OfType<BreakpointViewModel>()] : SelectedBreakpoint is { } one ? [one] : [];

    private async Task SaveAndApplyAsync(List<BreakpointViewModel> changed)
    {
        if (changed.Count == 0) return;
        await store.SaveAsync();
        if (!IsActive) return;
        foreach (var path in changed.Select(breakpoint => breakpoint.Path).Distinct(StringComparer.OrdinalIgnoreCase)) await ApplyFileBreakpointsAsync(path);
    }
    [RelayCommand] private void NavigateBreakpoint() { if (SelectedBreakpoint is { } selected) messenger.Send(new DebuggerSourceMessage(selected.Path, selected.Line, IsStop: false)); }
    /// <summary>Asks the shell to open the settings of the selected breakpoint.</summary>
    [RelayCommand] private void EditBreakpoint() { if (SelectedBreakpoint is { } selected) messenger.Send(new EditBreakpointMessage(selected)); }
    [RelayCommand] private Task EnableAllBreakpointsAsync() => SetAllBreakpointsAsync(true);
    [RelayCommand] private Task DisableAllBreakpointsAsync() => SetAllBreakpointsAsync(false);
    private Task SetAllBreakpointsAsync(bool enabled) => GuardAsync(async () =>
    {
        foreach (var breakpoint in Breakpoints) breakpoint.Enabled = enabled;
        foreach (var function in FunctionBreakpoints) function.Enabled = enabled; // Each saves and applies itself.
        await store.SaveAsync();
        if (IsActive) foreach (var path in store.Files) await ApplyFileBreakpointsAsync(path);
    });
    [RelayCommand] private Task AddWatchAsync() => GuardAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(WatchExpression)) return;
        var expression = WatchExpression.Trim(); if (!store.WatchExpressions.Contains(expression)) store.WatchExpressions.Add(expression);
        WatchExpression = ""; await store.SaveAsync();
        if (SelectedFrame is not null && IsStopped) await RefreshWatchesAsync(SelectedFrame.Id);
        else { ResetWatchRows(); foreach (var value in store.WatchExpressions) Watches.Add(new DebugVariableViewModel(value, "Run to evaluate", null, 0)); }
    });
    [RelayCommand] private Task ClearWatchesAsync() => GuardAsync(async () => { store.WatchExpressions.Clear(); ResetWatchRows(); await store.SaveAsync(); });
    [RelayCommand] private void ClearOutput() => output.Clear();

    /// <summary>
    /// A <c>breakpoint</c> event sent right after the answer can reach this thread first, because the answer goes through the thread pool on its way here.
    /// Applied then, the change would find no adapter id yet or be overwritten by the answer, so changes wait until the answers are in.
    /// </summary>
    private async Task ApplyFileBreakpointsAsync(string path)
    {
        var items = store.EnabledIn(path);
        // Run to cursor's line goes last, so the user's breakpoints keep the places their answers are read from.
        var temporary = RunToCursorBreakpointIn(path, items);
        applyingBreakpoints++;
        try
        {
            var answers = await client.SetBreakpointsAsync(path, temporary is null ? items.Select(x => x.ToRequest()) : [.. items.Select(x => x.ToRequest()), temporary]);
            foreach (var (item, answer) in items.Zip(answers)) item.Apply(answer);
            BindRunToCursor(path, items, temporary is null ? null : answers.ElementAtOrDefault(items.Length));
        }
        finally
        {
            if (--applyingBreakpoints == 0)
            {
                foreach (var changed in changesWhileApplying) ApplyChange(changed);
                changesWhileApplying.Clear();
            }
        }
    }
    private void ApplyChange(DapBreakpoint changed) { foreach (var item in store.Matching(changed)) item.ApplyChange(changed); }

    private void OnDebugEvent(DebugEvent message)
    {
        // Every other event, above all each line of the program's output, which the output buffer already batches,
        // would only queue an empty operation on the UI thread.
        if (message.Name is not ("stopped" or "continued" or "terminated" or "exited" or "breakpoint" or "module" or "capabilities" or "process"))
        {
            return;
        }

        dispatcher.Post(() => ApplyDebugEvent(message));
    }
    private void ApplyDebugEvent(DebugEvent message)
    {
        if (message.Name == "stopped")
        {
            var stopped = DapMessages.Stopped(message.Body);
            // Hit counts and tracepoints decide whether this stop is shown or silently resumed.
            if (stopped.Reason == "breakpoint" && Breakpoints.Any(b => b.Enabled && b.HasClientBehavior))
            {
                var version = ++stopVersion;
                _ = GuardAsync(() => HandleBreakpointStopAsync(stopped, version));
                return;
            }
            EnterStopped(stopped);
        }
        else if (message.Name == "continued") { IsStopped = false; Status = "Running"; stopVersion++; }
        else if (message.Name is "terminated" or "exited") { EndSession(); _ = GuardAsync(async () => await session.DisposeAsync()); }
        else if (message.Name == "breakpoint" && DapMessages.ChangedBreakpoint(message.Body) is { SourcePath: not null } changed)
        {
            if (applyingBreakpoints > 0) changesWhileApplying.Add(changed); else ApplyChange(changed);
        }
        else if (message.Name == "module" && DapMessages.Module(message.Body) is { } module) ApplyModule(module);
        else if (message.Name == "capabilities") ApplyCapabilities(message.Body);
        else if (message.Name == "process")
        {
            DebuggedProcessId = DapMessages.ProcessId(message.Body);
        }
    }

    /// <summary>A new module is added, a changed one replaces the row with its id, and a removed one goes.</summary>
    private void ApplyModule(DapModuleEvent change)
    {
        var module = change.Module;
        var known = allModules.FindIndex(existing => existing.Id == module.Id);
        var shown = -1;
        for (var index = 0; index < Modules.Count && shown < 0; index++) if (Modules[index].Id == module.Id) shown = index;
        if (change.Reason == "removed")
        {
            if (known >= 0) allModules.RemoveAt(known);
            if (shown >= 0) Modules.RemoveAt(shown);
        }
        else
        {
            // A change event may leave out what did not change.
            if (known >= 0 && allModules[known] is { } previous)
                module = module with { Name = module.Name.Length == 0 ? previous.Name : module.Name, Path = module.Path.Length == 0 ? previous.Path : module.Path, SymbolStatus = module.SymbolStatus.Length == 0 ? previous.SymbolStatus : module.SymbolStatus };
            if (known >= 0) allModules[known] = module; else allModules.Add(module);
            if (!MatchesModuleFilter(module)) { if (shown >= 0) Modules.RemoveAt(shown); }
            else if (shown >= 0) Modules[shown] = module;
            else Modules.Add(module);
        }
        OnPropertyChanged(nameof(ModuleSummary));
    }
    private bool MatchesModuleFilter(DebugModule module)
    {
        var filter = ModuleFilter.Trim();
        return filter.Length == 0 || module.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || module.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || module.SymbolStatus.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }
    private void ClearModules() { allModules.Clear(); Modules.Clear(); OnPropertyChanged(nameof(ModuleSummary)); }

    private void EnterStopped(DapStopped stopped)
    {
        // Before IsStopped, because those who hear of that read the stopped thread at once.
        threadId = stopped.ThreadId;
        StopReason = stopped.Reason ?? "breakpoint";
        stopVersion++;
        pauses++;
        IsActive = true;
        IsStopped = true;
        Status = "Paused · " + StopReason;
        EndRunToCursor(stopped);
        if (stopped.Reason != "exception") ExceptionReport = null;
        _ = GuardAsync(async () =>
        {
            var threads = await client.GetThreadsAsync();
            SelectedThread = null;
            Threads.Clear(); foreach (var thread in threads) Threads.Add(thread);
            SelectedThread = Threads.FirstOrDefault(x => x.Id == threadId) ?? Threads.FirstOrDefault();
            if (stopped.Reason == "exception") await ShowExceptionAsync(threadId);
        });
    }

    /// <summary>
    /// Applies a breakpoint's hit count and log message. The adapter stops on every hit whose condition is true;
    /// stops that do not reach the hit count, and every tracepoint hit, continue without showing a paused state.
    /// </summary>
    private async Task HandleBreakpointStopAsync(DapStopped stopped, int version)
    {
        var stoppedThread = stopped.ThreadId;
        var top = (await client.GetStackTraceAsync(stoppedThread, levels: 1)).FirstOrDefault();
        if (version != stopVersion) return;
        var path = top?.Path ?? "";
        var line = top?.Line ?? 0;
        var breakpoint = store.FindHit(stopped.HitBreakpointIds, path, line);
        if (breakpoint is null || !breakpoint.HasClientBehavior || runToCursor.IsReached(path, line, stopped.HitBreakpointIds)) { EnterStopped(stopped); return; }
        breakpoint.HitCount++;
        if (!WpfStudio.Contracts.HitCondition.TryParse(breakpoint.HitCondition, out var condition, out _)) condition = WpfStudio.Contracts.HitCondition.Always;
        if (condition.ShouldBreak(breakpoint.HitCount) && breakpoint.IsTracepoint && top is { } logged)
        {
            var frameId = logged.Id;
            var keywords = new Dictionary<string, string>
            {
                ["FUNCTION"] = logged.Name, ["TID"] = stoppedThread.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["FILEPOS"] = $"{Path.GetFileName(path)}({line})", ["HITCOUNT"] = breakpoint.HitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            var text = await WpfStudio.Contracts.TracepointMessage.FormatAsync(breakpoint.LogMessage, expression => EvaluateValueAsync(expression, frameId), keywords);
            output.Append(text + Environment.NewLine);
        }
        else if (condition.ShouldBreak(breakpoint.HitCount)) { EnterStopped(stopped); return; }
        if (version != stopVersion) return;
        await session.ContinueAsync(stoppedThread);
    }

    private async Task<string> EvaluateValueAsync(string expression, int frameId) => (await client.EvaluateAsync(expression, frameId, "watch")).Result;

    /// <summary>Evaluates a hovered expression in the selected frame for an editor DataTip; null when not paused or not evaluable.</summary>
    public async Task<string?> EvaluateDataTipAsync(string expression, CancellationToken cancellationToken = default)
    {
        if (!IsStopped || SelectedFrame is not { } frame) return null;
        var version = stopVersion;
        try
        {
            var value = await client.EvaluateAsync(expression, frame.Id, "hover", cancellationToken);
            if (version != stopVersion || !IsStopped) return null;
            return expression + " = " + value.Result + (value.Type.Length > 0 ? "  (" + value.Type + ")" : "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    /// <summary>Adds an expression to Watches, evaluating it immediately when paused.</summary>
    public Task AddWatchAsync(string expression)
    {
        WatchExpression = expression;
        return AddWatchCommand.ExecuteAsync(null);
    }

    private async Task RefreshFramesAsync()
    {
        var version = stopVersion;
        var frames = await client.GetStackTraceAsync(threadId, levels: 100);
        if (version != stopVersion || !IsStopped) return;
        SelectedFrame = null; Frames.Clear();
        foreach (var frame in frames) Frames.Add(frame);
        ShowStack();
        ForgetReturnedCalls();
        EndRunAt(Frames.FirstOrDefault());
        SelectedFrame = Frames.FirstOrDefault();
    }
    private async Task RefreshFrameAsync(DebugFrame frame)
    {
        if (!string.IsNullOrWhiteSpace(frame.Path) && frame.Line > 0) messenger.Send(new DebuggerSourceMessage(frame.Path, TextLineOf(frame.Path, frame.Line), IsStop: true));
        var version = stopVersion;
        var place = PlaceOf(frame);
        bool Current() => version == stopVersion && SelectedFrame?.Id == frame.Id && IsStopped;
        var values = new List<DebugVariableViewModel>();
        try
        {
            foreach (var scope in await client.GetScopesAsync(frame.Id))
            {
                if (!Current()) return;
                values.AddRange(await LoadVariablesAsync(scope.VariablesReference));
            }
        }
        catch
        {
            // What is shown is another frame's, or was so at another stop.
            if (Current()) KeepLocals();
            throw;
        }
        if (!Current()) return;
        ShowLocals(place, values);
        await RefreshWatchesAsync(frame.Id);
    }
    private Task<IReadOnlyList<DebugVariableViewModel>> LoadVariablesAsync(int reference) => LoadVariablesPageAsync(reference, 0, stopVersion);
    /// <summary>Loads the members behind a reference read at the stop <paramref name="version"/>, which their rows keep.</summary>
    private async Task<IReadOnlyList<DebugVariableViewModel>> LoadVariablesPageAsync(int reference, int start, int version)
    {
        var variables = await client.GetVariablesAsync(reference, start, 200);
        var items = variables.Select(value => Variable(value, reference, version)).ToList();
        if (items.Count == 200) items.Add(new DebugVariableViewModel("Next 200 values…", "Expand to load", null, reference, _ => MembersReadAt(version, reference, start + 200)));
        return items;
    }
    /// <summary>
    /// Opens a row read at the stop <paramref name="version"/>. The adapter's references last only until the program goes
    /// on, and may then name other objects, so a row kept from an earlier stop, such as an Immediate result, does not open.
    /// </summary>
    private Task<IReadOnlyList<DebugVariableViewModel>> MembersReadAt(int version, int reference, int start = 0) =>
        version == stopVersion && IsStopped ? LoadVariablesPageAsync(reference, start, version)
            : Task.FromException<IReadOnlyList<DebugVariableViewModel>>(new InvalidOperationException("The program has moved on since this value was read. Evaluate it again to see its members."));
    private async Task RefreshWatchesAsync(int frameId)
    {
        var version = stopVersion;
        var refresh = ++watchRefresh;
        var shown = 0;
        bool Current() => refresh == watchRefresh && version == stopVersion && IsStopped && SelectedFrame?.Id == frameId;
        foreach (var expression in store.WatchExpressions.ToArray())
        {
            try
            {
                var value = await client.EvaluateAsync(expression, frameId, "watch");
                if (!Current()) return;
                DebugValueRows.Put(Watches, shown++, Expression(expression, value.Result, value.Type, value.VariablesReference, frameId));
            }
            catch (Exception ex)
            {
                if (!Current()) return;
                DebugValueRows.Put(Watches, shown++, new DebugVariableViewModel(expression, ex.Message, null, 0));
            }
        }
        if (Current()) DebugValueRows.Trim(Watches, shown);
    }
    /// <summary>Empties the watches and supersedes any refresh still awaiting the adapter, whose answers would land on top of the newer rows.</summary>
    private int ResetWatchRows() { Watches.Clear(); return ++watchRefresh; }

    private void EndSession()
    {
        sessionEnds++;
        runToCursor.Finish();
        changesWhileApplying.Clear();
        IsActive = false;
        DebuggedProcessId = null;
        IsStopped = false;
        Status = "Session ended";
        store.MarkPending();
        programTexts.Clear();
        stopVersion++;
        SelectedThread = null;
        SelectedFrame = null;
        Threads.Clear();
        Frames.Clear();
        StackRows.Clear();
        ForgetLocals();
    }

    // The session is torn down as well: left active after its adapter crashed or sent an unreadable frame, it would refuse
    // every later launch with "Stop the active debugging session first", and could leave the program frozen at a breakpoint.
    private void OnError(string value) => dispatcher.Post(() => { Error = value; EndSession(); session.DisposeAsync().AsTask().Forget(); });
    private async Task GuardAsync(Func<Task> action) { try { Error = ""; await action(); } catch (Exception ex) { Error = ex.Message; } }
    public async ValueTask DisposeAsync() { output.Close(); session.EventReceived -= OnDebugEvent; session.Configuring = null; session.Output -= output.Append; session.Error -= OnError; await session.DisposeAsync(); }
}
