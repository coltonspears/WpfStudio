using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Inspection;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.Features.UiTestRecord;

/// <summary>What Build › Record UI test… needs from the shell. Every member is called on the UI thread.</summary>
public interface IUiTestRecordHost
{
    /// <summary>The session of the app WpfStudio runs with inspection while it is connected, paused in the debugger or not; null otherwise.</summary>
    IInspectionSession? UiTestSession { get; }
    /// <summary>The open solution or folder; null when nothing is open. The recording is kept per solution.</summary>
    string? UiTestWorkspacePath { get; }
    /// <summary>The program the startup project builds; null when no project of the solution builds one.</summary>
    UiTestRecordApp? UiTestApp();
    /// <summary>The solution's xUnit, NUnit and MSTest projects.</summary>
    Task<IReadOnlyList<UiTestRecordTestProject>> UiTestProjectsAsync(CancellationToken token);
    /// <summary>Builds and starts the startup project with inspection, as Debug › Run with XAML inspection does.</summary>
    Task StartUiTestAppAsync();
    /// <summary>Lets the user click an element in the app, as Live XAML's Pick from app does.</summary>
    Task<UiTestRecordPick> PickUiTestElementAsync(CancellationToken token);
    /// <summary>Writes the AutomationId on the step's element in its XAML, through the editor so Undo workspace edit takes it back.</summary>
    Task<UiTestRecordOutcome> AddUiTestAutomationIdAsync(UiTestRecordStep step, string automationId, CancellationToken token);
    /// <summary>Why the test class cannot be written to <paramref name="file"/>: the file exists, or the project has a type of that name.</summary>
    Task<string?> UiTestClassProblemAsync(UiTestRecordTestProject project, string className, string file, CancellationToken token);
    /// <summary>Creates the file in the editor after the change review and opens it. Never changes an existing file.</summary>
    Task<UiTestRecordOutcome> CreateUiTestFileAsync(string path, string text);
    /// <summary>Opens the NuGet pane on the project with the package searched for. Never changes the project itself.</summary>
    Task OpenUiTestPackageAsync(string projectPath, string package);
    CancellationToken UiTestLifetime { get; }
    void ShowUiTestStatus(string status);
    void UiTestRecordOpenChanged(bool isOpen);
    void ReportUiTestFault(Exception fault);
}

/// <summary>
/// Build › Record UI test…: records clicks, typing, choices and shortcuts in the app WpfStudio runs with inspection, as steps the user can
/// reorder, delete and add checks to, then writes them as a new test class in a test project. The steps of each solution are kept between
/// sessions. Steps arrive on the inspection connection's thread and are added on the UI thread.
/// </summary>
public sealed partial class UiTestRecordViewModel : ObservableObject
{
    public const int MostSteps = UiTestRecordProtocol.MaximumSteps;
    public const string DefaultClassName = "RecordedUiTests", DefaultMethodName = "ReplaysTheRecording";
    private const int MostEarlyNotifications = 50, MostNotes = 50;

    private readonly IUiTestRecordHost _host;
    private readonly IUiDispatcher _dispatcher;
    private readonly WorkspaceStateStore<UiTestRecordSavedState> _store;
    private string? _loadedFor;
    private bool _loaded, _restoring;
    private string? _savedProject;
    private IInspectionSession? _recordingSession;
    private Action<UiTestRecordStepNotification>? _handler;
    private long _recording, _lastSequence;
    private bool _starting;
    private readonly List<UiTestRecordStepNotification> _early = [];
    private CancellationTokenSource? _pick;

    public UiTestRecordViewModel(IUiTestRecordHost host, IUiDispatcher dispatcher, WorkspaceStateStore<UiTestRecordSavedState> store)
    {
        _host = host;
        _dispatcher = dispatcher;
        _store = store;
        SelectedDriver = Drivers[0];
        Steps.CollectionChanged += StepsChanged;
        UpdateConnection();
    }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => _host.UiTestRecordOpenChanged(value);

    /// <summary>What happened last, or what to do next.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    // ------------------------------------------------------------------ The app

    /// <summary>An app runs with inspection and its agent can record.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecordCommand), nameof(AddCheckCommand))]
    public partial bool IsConnected { get; private set; }

    /// <summary>No app runs with inspection: Start with inspection is offered.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartAppCommand))]
    public partial bool NeedsApp { get; private set; } = true;

    [ObservableProperty]
    public partial string ConnectionText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecordCommand), nameof(StopCommand), nameof(ClearCommand), nameof(GenerateCommand))]
    public partial bool IsRecording { get; private set; }

    /// <summary>Recording is starting or stopping.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecordCommand), nameof(StopCommand), nameof(StartAppCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The app stopped recording at its limit of steps.</summary>
    [ObservableProperty]
    public partial bool CapReached { get; private set; }

    /// <summary>The shell's live inspection connected, disconnected or paused: what can be done changes, and a recording in an app that went away ends.</summary>
    public void ConnectionChanged()
    {
        var session = _host.UiTestSession;
        if (_recordingSession is { } recording && !ReferenceEquals(session, recording))
        {
            Detach();
            IsRecording = false;
            StatusText = "The app closed or disconnected, so recording stopped. The steps recorded before are kept.";
        }
        UpdateConnection();
    }

    private void UpdateConnection()
    {
        var session = _host.UiTestSession;
        bool capable = session?.Hello?.Capabilities.Contains(UiTestRecordProtocol.Capability) == true;
        NeedsApp = session is null;
        IsConnected = session is { IsDebuggerPaused: false } && capable;
        ConnectionText = session is null ? "No app is running with inspection. Start the startup project with inspection, then record."
            : !capable ? "The running app's inspection agent cannot record UI tests. Run it with inspection again from this version of WpfStudio."
            : session.IsDebuggerPaused ? "The app is stopped in the debugger. Continue it to record or add a check."
            : IsRecording ? "Recording. Use the app: clicks, typing, choices and shortcuts are added below as they happen."
            : "Connected to the app running with inspection.";
    }

    [RelayCommand(CanExecute = nameof(CanStartApp))]
    private async Task StartAppAsync()
    {
        StatusText = "Building and starting the startup project with inspection…";
        await _host.StartUiTestAppAsync();
        UpdateConnection();
        if (!NeedsApp) StatusText = "The app is running with inspection. Record when you are ready.";
    }

    private bool CanStartApp() => NeedsApp && !IsBusy;

    // ------------------------------------------------------------------ Opening and keeping

    /// <summary>Opens the view with the solution's recording and test projects.</summary>
    public async Task OpenAsync()
    {
        IsOpen = true;
        ConnectionChanged();
        await EnsureLoadedAsync();
        await RefreshProjectsAsync();
    }

    [RelayCommand]
    private void Close()
    {
        _pick?.Cancel();
        IsOpen = false;
        Save();
    }

    /// <summary>Reads the solution's recording the first time it is needed, and again once another solution is open. Never while recording.</summary>
    private async Task EnsureLoadedAsync()
    {
        var path = _host.UiTestWorkspacePath;
        if (IsRecording || _loaded && string.Equals(path, _loadedFor, StringComparison.OrdinalIgnoreCase)) return;
        bool adopt = _loaded && _loadedFor is null && Steps.Count > 0;
        _loaded = true;
        _loadedFor = path;
        if (adopt)
        {
            Save();
            return;
        }
        Restore(null);
        if (path is null) return;
        var saved = await _store.LoadAsync(path, _host.UiTestLifetime);
        if (!string.Equals(path, _loadedFor, StringComparison.OrdinalIgnoreCase) || IsRecording) return;
        Restore(saved.FirstOrDefault());
    }

    private void Restore(UiTestRecordSavedState? state)
    {
        _restoring = true;
        try
        {
            Steps.Clear();
            Notes.Clear();
            CapReached = false;
            IdStep = null;
            CheckDraft = null;
            SelectedTestProject = null;
            foreach (var step in (state?.Steps ?? []).Where(UiTestRecordProtocol.IsValid).Take(MostSteps)) Steps.Add(Row(step));
            ClassName = UiTestRecordNames.IdentifierProblem(state?.ClassName, "class") is null ? state!.ClassName! : DefaultClassName;
            MethodName = UiTestRecordNames.IdentifierProblem(state?.MethodName, "method") is null ? state!.MethodName! : DefaultMethodName;
            SelectedDriver = Drivers.FirstOrDefault(choice => choice.Driver == state?.Driver) ?? Drivers[0];
            _savedProject = state?.Project;
            if (_savedProject is not null && TestProjects.FirstOrDefault(project => project.Name == _savedProject) is { } project) SelectedTestProject = project;
        }
        finally
        {
            _restoring = false;
        }
        Renumber();
    }

    /// <summary>Writes the recording for the solution it belongs to. Steps are numbered in their order, as a saved recording requires.</summary>
    private void Save()
    {
        if (_restoring || !_loaded || _loadedFor is not { } path) return;
        var steps = Steps.Select((row, index) => row.Step with { Sequence = index + 1 }).ToArray();
        var state = new UiTestRecordSavedState(steps, ClassName, MethodName, SelectedDriver.Driver, SelectedTestProject?.Name ?? _savedProject);
        _store.SaveAsync(path, [state], _host.UiTestLifetime).Forget(_host.ReportUiTestFault);
    }

    // ------------------------------------------------------------------ Recording

    public ObservableCollection<UiTestRecordStepViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteStepCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(AddAutomationIdCommand))]
    public partial UiTestRecordStepViewModel? SelectedStep { get; set; }

    /// <summary>"12 steps · 3 weak".</summary>
    [ObservableProperty]
    public partial string SummaryText { get; private set; } = "No steps yet.";

    [RelayCommand(CanExecute = nameof(CanRecord))]
    private async Task RecordAsync()
    {
        try
        {
            await StartRecordingAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusText = exception.Message;
        }
    }

    private bool CanRecord() => IsConnected && !IsRecording && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => StopRecordingAsync();

    private bool CanStop() => IsRecording && !IsBusy;

    /// <summary>
    /// Starts recording in the app; steps are added after the ones already in the list, unless <paramref name="clear"/> deletes those first.
    /// Returns what to tell the user.
    /// </summary>
    /// <exception cref="InvalidOperationException">No app runs with inspection, it cannot record, or the list is full; the message says which.</exception>
    public async Task<string> StartRecordingAsync(bool clear = false)
    {
        await EnsureLoadedAsync();
        if (IsRecording) return "Already recording. Use the app; stop the recording to see every step.";
        if (clear && Steps.Count > 0) Clear();
        if (IsBusy) throw new InvalidOperationException("Recording is starting or stopping. Try again in a moment.");
        var session = _host.UiTestSession ?? throw new InvalidOperationException(
            "No app is running with inspection. Start it with Debug › Run with XAML inspection (or Record UI test… › Start with inspection), then record.");
        if (session.Hello?.Capabilities.Contains(UiTestRecordProtocol.Capability) != true)
            throw new InvalidOperationException("The running app's inspection agent cannot record UI tests. Run it with inspection again from this version of WpfStudio.");
        if (session.IsDebuggerPaused) throw new InvalidOperationException("The app is stopped in the debugger. Continue it, then record.");
        int room = MostSteps - Steps.Count;
        if (room <= 0) throw new InvalidOperationException($"The recording holds {MostSteps:N0} steps, the most it keeps. Delete steps or clear the recording to record more.");
        IsBusy = true;
        _recordingSession = session;
        _starting = true;
        _early.Clear();
        _handler = notification => _dispatcher.Post(() => Arrived(notification, session));
        session.UiTestStepsRecorded += _handler;
        bool started = false;
        try
        {
            var state = await session.StartUiTestRecordingAsync(new(room), _host.UiTestLifetime);
            if (!state.IsRecording) throw new InvalidOperationException(state.Status ?? "The app did not start recording.");
            if (!ReferenceEquals(_recordingSession, session)) throw new InvalidOperationException("The app disconnected while recording started.");
            started = true;
            _recording = state.Recording;
            _lastSequence = 0;
            _starting = false;
            CapReached = false;
            IsRecording = true;
            foreach (var early in _early.ToArray()) Arrived(early, session);
            _early.Clear();
            StatusText = "Recording. Use the app; each step is added to the list as it happens. Stop when you are done.";
            UpdateConnection();
            return StatusText;
        }
        finally
        {
            _starting = false;
            IsBusy = false;
            if (!started) Detach();
        }
    }

    /// <summary>Stops recording and adds the steps the app still held, such as typing under way. Returns the whole recording.</summary>
    public async Task<UiTestRecordSnapshot> StopRecordingAsync()
    {
        if (!IsRecording || _recordingSession is not { } session) return Snapshot();
        IsBusy = true;
        try
        {
            var state = await session.StopUiTestRecordingAsync(new(), _host.UiTestLifetime);
            if (ReferenceEquals(_recordingSession, session) && state.Recording == _recording && state.Steps is { } steps) Add(steps);
            if (state.CapReached) CapReached = true;
            StatusText = state.Status is { Length: > 0 } status ? status : $"Recording stopped. {SummaryText}";
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusText = "The app did not answer when recording stopped, so the last steps may be missing. " + exception.Message;
        }
        finally
        {
            Detach();
            IsRecording = false;
            IsBusy = false;
            UpdateConnection();
        }
        return Snapshot();
    }

    /// <summary>The recording as the agent tools read it.</summary>
    public UiTestRecordSnapshot Snapshot() => new(IsRecording, [.. Steps.Select(row => row.Step)], CapReached, StatusText.Length > 0 ? StatusText : null);

    /// <summary>The steps as they are, after reading the solution's saved recording if that has not happened yet.</summary>
    public async Task<UiTestRecordSnapshot> SnapshotAsync()
    {
        await EnsureLoadedAsync();
        return Snapshot();
    }

    private void Arrived(UiTestRecordStepNotification notification, IInspectionSession session)
    {
        if (!ReferenceEquals(session, _recordingSession)) return;
        if (_starting)
        {
            // The app can send steps before its answer to Start arrives; they wait for the recording's number.
            if (_early.Count < MostEarlyNotifications) _early.Add(notification);
            return;
        }
        if (notification.Recording != _recording || !IsRecording) return;
        Add(notification.Steps);
        if (notification.CapReached && !CapReached)
        {
            CapReached = true;
            StatusText = notification.Status ?? "The app stopped recording at its limit of steps. Stop, delete some, and record again to add more.";
        }
    }

    /// <summary>Adds the steps not added yet, in the app's order. A step deleted from the list is not added again.</summary>
    private void Add(IEnumerable<UiTestRecordStep> steps)
    {
        int added = 0;
        foreach (var step in steps.OrderBy(step => step.Sequence))
        {
            if (step.Sequence <= _lastSequence) continue;
            _lastSequence = step.Sequence;
            if (!UiTestRecordProtocol.IsValid(step)) continue;
            if (Steps.Count >= MostSteps)
            {
                CapReached = true;
                break;
            }
            Steps.Add(Row(Prepared(step)));
            added++;
        }
        if (added == 0) return;
        Renumber();
        Save();
    }

    /// <summary>A password step gets an environment variable named after its field, which the user can change.</summary>
    private static UiTestRecordStep Prepared(UiTestRecordStep step) =>
        step.Kind == UiTestRecordKinds.Secret && UiTestRecordNames.VariableProblem(step.Variable) is not null
            ? step with { Variable = UiTestRecordNames.ProposeVariable(step.Target.Value) }
            : step;

    private UiTestRecordStepViewModel Row(UiTestRecordStep step) => new(step, _ => Save());

    private void Detach()
    {
        if (_recordingSession is { } session && _handler is { } handler) session.UiTestStepsRecorded -= handler;
        _recordingSession = null;
        _handler = null;
        _early.Clear();
        _starting = false;
    }

    private void StepsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        int weak = Steps.Count(row => row.IsWeak);
        SummaryText = Steps.Count == 0 ? "No steps yet."
            : $"{Steps.Count:N0} {(Steps.Count == 1 ? "step" : "steps")} · {weak:N0} weak" + (CapReached ? " · limit reached" : "");
        ClearCommand.NotifyCanExecuteChanged();
        GenerateCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        AddAutomationIdCommand.NotifyCanExecuteChanged();
    }

    private void Renumber()
    {
        for (int i = 0; i < Steps.Count; i++) Steps[i].Number = i + 1;
        StepsChanged(null, new(NotifyCollectionChangedAction.Reset));
    }

    // ------------------------------------------------------------------ Editing the steps

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteStep()
    {
        if (SelectedStep is not { } row) return;
        int index = Steps.IndexOf(row);
        Steps.RemoveAt(index);
        if (ReferenceEquals(IdStep, row)) IdStep = null;
        SelectedStep = Steps.Count == 0 ? null : Steps[Math.Min(index, Steps.Count - 1)];
        Renumber();
        Save();
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    private bool CanMoveUp() => SelectedStep is { } row && Steps.IndexOf(row) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private bool CanMoveDown() => SelectedStep is { } row && Steps.IndexOf(row) is int index && index >= 0 && index < Steps.Count - 1;

    private void Move(int by)
    {
        if (SelectedStep is not { } row) return;
        int index = Steps.IndexOf(row), target = index + by;
        if (index < 0 || target < 0 || target >= Steps.Count) return;
        Steps.Move(index, target);
        SelectedStep = row;
        Renumber();
        Save();
    }

    private bool HasSelection() => SelectedStep is not null;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        Steps.Clear();
        IdStep = null;
        CheckDraft = null;
        CapReached = false;
        Notes.Clear();
        StatusText = "The recording is cleared.";
        Renumber();
        Save();
    }

    private bool CanClear() => Steps.Count > 0 && !IsRecording;

    // ------------------------------------------------------------------ Add check

    /// <summary>Waiting for the user to click the element to check in the app.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCheckCommand))]
    public partial bool IsPicking { get; private set; }

    /// <summary>The check being set up; null when none is.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCheckCommand), nameof(ConfirmCheckCommand))]
    public partial UiTestRecordCheckDraft? CheckDraft { get; private set; }

    [RelayCommand(CanExecute = nameof(CanAddCheck))]
    private async Task AddCheckAsync()
    {
        if (_host.UiTestSession is not { } session) return;
        var pick = _pick = new CancellationTokenSource();
        IsPicking = true;
        StatusText = "Click the element to check in the app. Press Escape there to cancel.";
        try
        {
            var picked = await _host.PickUiTestElementAsync(pick.Token);
            if (picked.NodeId is not { } id)
            {
                StatusText = picked.Status;
                return;
            }
            if (!ReferenceEquals(_host.UiTestSession, session))
            {
                StatusText = "The app disconnected before the check was added.";
                return;
            }
            var state = await session.DescribeUiTestElementAsync(new(id), _host.UiTestLifetime);
            if (!state.Available || state.Target is not { } target)
            {
                StatusText = state.Status ?? "The element is no longer in the app. Pick it again.";
                return;
            }
            if (target.Kind == UiTestRecordLocatorKinds.None)
            {
                StatusText = "A test could not find this element: it has no AutomationId, name or text, and it is not inside a window. Pick another element.";
                return;
            }
            CheckDraft = new(state);
            StatusText = "Choose what the test checks and the value it expects. The values are the element's state now.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "No element was picked.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusText = "The check could not be added: " + exception.Message;
        }
        finally
        {
            IsPicking = false;
            if (ReferenceEquals(_pick, pick)) _pick = null;
            pick.Dispose();
        }
    }

    private bool CanAddCheck() => IsConnected && !IsPicking && CheckDraft is null;

    [RelayCommand]
    private void CancelPick() => _pick?.Cancel();

    /// <summary>Adds the check after the selected step, or at the end.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmCheck))]
    private void ConfirmCheck()
    {
        if (CheckDraft?.ToStep() is not { } step)
        {
            if (CheckDraft?.Problem is { } problem) StatusText = problem;
            return;
        }
        if (Steps.Count >= MostSteps)
        {
            StatusText = $"The recording holds {MostSteps:N0} steps, the most it keeps. Delete a step first.";
            return;
        }
        var row = Row(step);
        int at = SelectedStep is { } selected && Steps.IndexOf(selected) is int index && index >= 0 ? index + 1 : Steps.Count;
        Steps.Insert(at, row);
        SelectedStep = row;
        CheckDraft = null;
        StatusText = "Check added: " + row.Description + ".";
        Renumber();
        Save();
    }

    private bool CanConfirmCheck() => CheckDraft is not null;

    [RelayCommand]
    private void CancelCheck()
    {
        CheckDraft = null;
        StatusText = "No check was added.";
    }

    // ------------------------------------------------------------------ Add AutomationId

    /// <summary>The weak step whose element is being given an AutomationId; null when none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationIdProblem))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAutomationIdCommand))]
    public partial UiTestRecordStepViewModel? IdStep { get; private set; }

    /// <summary>The id to write, proposed from the element's text and type; any id the user prefers, so it is typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationIdProblem))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAutomationIdCommand))]
    public partial string AutomationIdText { get; set; } = "";

    public string? AutomationIdProblem => IdStep is null ? null : UiTestRecordAutomationId.Problem(AutomationIdText);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAutomationIdCommand), nameof(AddAutomationIdCommand))]
    public partial bool IsWritingId { get; private set; }

    [RelayCommand(CanExecute = nameof(CanAddAutomationId))]
    private void AddAutomationId()
    {
        if (SelectedStep is not { CanAddAutomationId: true } row) return;
        var step = row.Step;
        string? text = step.Target.Kind is UiTestRecordLocatorKinds.AutomationName or UiTestRecordLocatorKinds.Text ? step.Target.Value
            : step.Kind == UiTestRecordKinds.Click ? step.Value : null;
        var taken = Steps.Where(other => other.Step.Target.Kind == UiTestRecordLocatorKinds.AutomationId).Select(other => other.Step.Target.Value ?? "");
        AutomationIdText = UiTestRecordNames.ProposeAutomationId(step.ElementType, text, taken);
        IdStep = row;
        StatusText = "WpfStudio writes AutomationProperties.AutomationId on the element in its XAML. Check the id, then add it.";
    }

    private bool CanAddAutomationId() => SelectedStep is { CanAddAutomationId: true } && !IsWritingId;

    [RelayCommand(CanExecute = nameof(CanConfirmAutomationId))]
    private async Task ConfirmAutomationIdAsync()
    {
        if (IdStep is not { } row || AutomationIdProblem is not null) return;
        string id = AutomationIdText.Trim();
        var step = row.Step;
        IsWritingId = true;
        try
        {
            var outcome = await _host.AddUiTestAutomationIdAsync(step, id, _host.UiTestLifetime);
            StatusText = outcome.Status;
            if (!outcome.Success) return;
            // Every step on the same element is found by the new id from now on.
            foreach (var other in Steps.Where(other => SameElement(other.Step, step)))
                other.Replace(other.Step with { Target = new(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, id, other.Step.Target.ControlType) });
            IdStep = null;
            Renumber();
            Save();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusText = "The AutomationId could not be added: " + exception.Message;
        }
        finally
        {
            IsWritingId = false;
        }
    }

    private bool CanConfirmAutomationId() => IdStep is not null && AutomationIdProblem is null && !IsWritingId;

    [RelayCommand]
    private void CancelAutomationId() => IdStep = null;

    private static bool SameElement(UiTestRecordStep first, UiTestRecordStep second) =>
        first.Source is { } source && source == second.Source && first.ElementType == second.ElementType && first.Target == second.Target;

    // ------------------------------------------------------------------ Generate

    public IReadOnlyList<UiTestRecordDriverChoice> Drivers { get; } =
    [
        new(UiTestRecordDriver.FlaUI, "FlaUI (UIA3)", "Uses the FlaUI.UIA3 package, which the test project must reference."),
        new(UiTestRecordDriver.UiAutomation, "UI Automation (no package)", "Uses .NET's System.Windows.Automation; the test project must target Windows with UseWPF or UseWindowsForms."),
    ];

    public ObservableCollection<UiTestRecordTestProject> TestProjects { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageNotice), nameof(CanOpenPackage), nameof(TargetText))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(OpenPackageCommand))]
    public partial UiTestRecordTestProject? SelectedTestProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageNotice), nameof(CanOpenPackage))]
    [NotifyCanExecuteChangedFor(nameof(OpenPackageCommand))]
    public partial UiTestRecordDriverChoice SelectedDriver { get; set; }

    /// <summary>The test class's name; any name the user chooses, so it is typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamesProblem), nameof(TargetText))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    public partial string ClassName { get; set; } = DefaultClassName;

    /// <summary>The test method's name; any name the user chooses, so it is typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamesProblem))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    public partial string MethodName { get; set; } = DefaultMethodName;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    public partial bool IsGenerating { get; private set; }

    /// <summary>Why the solution offers nowhere to put the test; null when it has a test project.</summary>
    [ObservableProperty]
    public partial string? ProjectsNotice { get; private set; }

    /// <summary>Steps the test cannot replay, and other notes from the last Generate.</summary>
    public ObservableCollection<string> Notes { get; } = [];

    public string? NamesProblem => UiTestRecordNames.NamesProblem(ClassName, MethodName);

    public string TargetText => SelectedTestProject is { } project && UiTestRecordNames.IdentifierProblem(ClassName, "class") is null
        ? $"Creates {ClassName}.cs in {project.Name}, in namespace {project.Namespace}." : "";

    /// <summary>What the chosen project lacks for the chosen driver; null when it has it.</summary>
    public string? PackageNotice => SelectedTestProject is not { } project ? null
        : SelectedDriver.Driver == UiTestRecordDriver.FlaUI && !project.ReferencesFlaUI
            ? $"{project.Name} does not reference {UiTestRecordTestProjects.FlaUIPackage}, which the test needs to build. Add the package in NuGet, or choose UI Automation."
        : SelectedDriver.Driver == UiTestRecordDriver.UiAutomation && !project.HasWindowsDesktop
            ? $"{project.Name} does not target Windows with UseWPF or UseWindowsForms, which System.Windows.Automation needs. Set that in the project, or choose FlaUI."
        : null;

    public bool CanOpenPackage => SelectedTestProject is { ReferencesFlaUI: false } && SelectedDriver.Driver == UiTestRecordDriver.FlaUI;

    /// <summary>Lists the solution's test projects again, keeping the chosen one.</summary>
    [RelayCommand]
    private async Task RefreshProjectsAsync()
    {
        var projects = await _host.UiTestProjectsAsync(_host.UiTestLifetime);
        string? chosen = SelectedTestProject?.Name ?? _savedProject;
        TestProjects.Clear();
        foreach (var project in projects) TestProjects.Add(project);
        SelectedTestProject = TestProjects.FirstOrDefault(project => project.Name == chosen) ?? TestProjects.FirstOrDefault();
        ProjectsNotice = TestProjects.Count > 0 ? null
            : _host.UiTestWorkspacePath is null ? "Open the app's solution: the test goes into one of its test projects."
            : "The solution has no xUnit, NUnit or MSTest project. Add one, then generate the test into it.";
    }

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private async Task GenerateAsync()
    {
        if (SelectedTestProject is not { } project) return;
        if (NamesProblem is { } names)
        {
            StatusText = names;
            return;
        }
        if (_host.UiTestApp() is not { } app)
        {
            StatusText = "No project of the solution builds a program, so the test would have nothing to start.";
            return;
        }
        if (Steps.FirstOrDefault(row => row.VariableProblem is not null) is { } secret)
        {
            StatusText = $"Step {secret.Number}: {secret.VariableProblem}";
            return;
        }
        string className = ClassName, file = Path.Combine(Path.GetDirectoryName(project.ProjectPath) ?? "", className + ".cs");
        IsGenerating = true;
        try
        {
            if (await _host.UiTestClassProblemAsync(project, className, file, _host.UiTestLifetime) is { } problem)
            {
                StatusText = problem;
                return;
            }
            var code = UiTestRecordCodeGenerator.Generate([.. Steps.Select(row => row.Step)],
                new(project.Namespace, className, MethodName, app.Path, SelectedDriver.Driver, project.Framework, app.Name));
            Notes.Clear();
            foreach (var note in code.Notes.Take(MostNotes)) Notes.Add(note);
            if (code.Notes.Count > MostNotes) Notes.Add($"{code.Notes.Count - MostNotes:N0} more notes are in the file's comments.");
            if (PackageNotice is { } notice) Notes.Add(notice);
            _savedProject = project.Name;
            Save();
            var outcome = await _host.CreateUiTestFileAsync(file, code.Text);
            StatusText = outcome.Status;
            if (!outcome.Success) return;
            _host.ShowUiTestStatus(outcome.Status);
            IsOpen = false;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusText = "The test could not be created: " + exception.Message;
        }
        finally
        {
            IsGenerating = false;
        }
    }

    private bool CanGenerate() => Steps.Count > 0 && !IsRecording && !IsGenerating && SelectedTestProject is not null && NamesProblem is null;

    [RelayCommand(CanExecute = nameof(CanOpenPackage))]
    private async Task OpenPackageAsync()
    {
        if (SelectedTestProject is not { } project) return;
        Save();
        IsOpen = false;
        await _host.OpenUiTestPackageAsync(project.ProjectPath, UiTestRecordTestProjects.FlaUIPackage);
    }

    partial void OnSelectedDriverChanged(UiTestRecordDriverChoice value) => Save();

    partial void OnSelectedTestProjectChanged(UiTestRecordTestProject? value)
    {
        if (value is not null && !_restoring) _savedProject = value.Name;
    }

    /// <summary>Where a generated test would go and what it starts, for uitest_generate; <paramref name="testProject"/> null for the chosen or first test project.</summary>
    /// <exception cref="InvalidOperationException">Nothing is open, no project builds a program, or no test project has that name.</exception>
    public async Task<UiTestRecordGenerateContext> GenerateContextAsync(string? testProject)
    {
        if (_host.UiTestWorkspacePath is null) throw new InvalidOperationException("Nothing is open in WpfStudio. Open the app's solution first.");
        var app = _host.UiTestApp() ?? throw new InvalidOperationException("No project of the open solution builds a program, so a test would have nothing to start.");
        var projects = await _host.UiTestProjectsAsync(_host.UiTestLifetime);
        UiTestRecordTestProject? chosen;
        if (testProject is null) chosen = projects.FirstOrDefault(project => project.Name == SelectedTestProject?.Name) ?? projects.FirstOrDefault();
        else
        {
            chosen = projects.FirstOrDefault(project => project.Name.Equals(testProject, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(project.ProjectPath).Equals(testProject, StringComparison.OrdinalIgnoreCase)
                || project.ProjectPath.Equals(testProject, StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
                throw new InvalidOperationException(projects.Count == 0 ? "The solution has no xUnit, NUnit or MSTest project."
                    : $"No test project is named '{testProject}'. The solution's test projects are: {string.Join(", ", projects.Take(20).Select(project => project.Name))}.");
        }
        return chosen is null
            ? new(app.Path, app.Name, null, UiTestRecordNames.Namespace(app.Name + ".UiTests"), UiTestRecordTestFramework.XUnit, false, false)
            : new(app.Path, app.Name, chosen.Name, chosen.Namespace, chosen.Framework, chosen.ReferencesFlaUI, chosen.HasWindowsDesktop);
    }
}
