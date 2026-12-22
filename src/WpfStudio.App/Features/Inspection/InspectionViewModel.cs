using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.BindingDiagnostics;
using WpfStudio.App.Features.Layout;
using WpfStudio.Contracts;
using WpfStudio.Core.Inputs;
using WpfStudio.Core.Wpf;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.Features.Inspection;

public sealed partial class RuntimeNodeViewModel(InspectionNode node) : ObservableObject, Behaviors.ITreeRow
{
    System.Collections.IEnumerable Behaviors.ITreeRow.ChildRows => Children;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial InspectionNode Node { get; set; } = node;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public ObservableCollection<RuntimeNodeViewModel> Children { get; } = [];

    public string Label => Node.Type.Split('.').Last() + (string.IsNullOrEmpty(Node.Name) ? "" : " #" + Node.Name) +
        (string.IsNullOrEmpty(Node.WindowTitle) ? "" : " · " + Node.WindowTitle);
}

/// <summary>An element the user clicked in the app for a UI test check: its node in the latest tree, or why there is none.</summary>
public sealed record UiTestRecordPick(string? NodeId, string Status);

/// <summary>Inspection of an application's actual objects, independent of the preview host.</summary>
public sealed partial class InspectionViewModel(IUiDispatcher dispatcher, TimeProvider? time = null) : ObservableObject, IAsyncDisposable
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private IInspectionSession? _session;
    private Action? _stateChanged;
    private CancellationTokenSource? _poll;
    private long _generation, _selection, _revision;
    private bool _refreshing, _rebuilding, _preservingTreeSelection, _debugging, _disposed;
    private readonly Dictionary<string, RuntimeNodeViewModel> _nodes = new(StringComparer.Ordinal);
    private IInspectionRequestHost? _host;

    /// <summary>Connects the one owner that answers inspection's requests. A second owner is refused rather than replacing the first's answers.</summary>
    public void AttachHost(IInspectionRequestHost host)
    {
        if (_host is not null) throw new InvalidOperationException("Live inspection already has a host.");
        _host = host;
    }

    public ObservableCollection<RuntimeNodeViewModel> Tree { get; } = [];
    public ObservableCollection<InspectionProperty> Properties { get; } = [];
    public ObservableCollection<InspectionProperty> Bindings { get; } = [];
    public ObservableCollection<InspectionTrace> Traces { get; } = [];

    [ObservableProperty]
    public partial RuntimeNodeViewModel? SelectedNode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPropertySelection))]
    public partial InspectionProperty? SelectedProperty { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Launch a WPF project with inspection to observe its actual UI and bindings.";

    [ObservableProperty]
    public partial string SessionDescription { get; set; } = "No running application connected";

    [ObservableProperty]
    public partial string DataContextDescription { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Freshness))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Freshness))]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial bool AutoRefresh { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowLogicalTree { get; set; }

    public string Freshness => IsPaused ? "Debugger paused · last snapshot; inspection resumes when execution continues"
        : !IsConnected ? "Disconnected · displayed observations are from the last snapshot" : "Running application · live observations and temporary property edits";

    public async Task AttachAsync(IInspectionSession session, bool debugging = false, CancellationToken cancellationToken = default)
    {
        var disconnect = DisconnectAsync();
        var replacing = _generation;
        await disconnect;
        if (_disposed || replacing != _generation)
        {
            await session.DisposeAsync();
            return;
        }
        _session = session;
        _debugging = debugging;
        var generation = ++_generation;
        _poll = new CancellationTokenSource();
        var token = _poll.Token;
        Tree.Clear();
        _nodes.Clear();
        _lastNodes = [];
        _revision = 0;
        Properties.Clear();
        Bindings.Clear();
        Traces.Clear();
        SelectedNode = null;
        ResetDevTools();
        SessionDescription = "Waiting for the launched application…";
        _stateChanged = () => dispatcher.Post(() =>
        {
            if (generation == _generation && ReferenceEquals(_session, session)) UpdateState();
        });
        session.StateChanged += _stateChanged;
        UpdateState();
        StartHotReload(generation);
        try
        {
            var hello = await session.WaitForConnectionAsync(cancellationToken);
            if (generation != _generation || _disposed) return;
            SessionDescription = $"Process {hello.ProcessId} · .NET {hello.RuntimeVersion} · agent {hello.AgentVersion}";
            UpdateState();
            await RefreshAsync();
            PollAsync(generation, token).Forget(ReportFault);
        }
        catch (OperationCanceledException)
        {
            if (generation == _generation)
            {
                await DisconnectAsync();
                Status = "Inspection connection cancelled. The application keeps running.";
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation == _generation)
            {
                UpdateState();
                Status = "Inspection unavailable: " + exception.Message;
            }
        }
    }

    private void UpdateState()
    {
        IsConnected = _session?.IsConnected == true;
        IsPaused = _session?.IsDebuggerPaused == true;
        Status = _session?.Status ?? "Inspector disconnected. The application keeps running.";
        UpdateDevToolsState();
        UpdateLayoutState();
        UpdateAppearanceState();
        RefreshSourceState();
    }

    public void SetDebuggerState(bool stopped)
    {
        if (!_debugging) return;
        _session?.SetDebuggerPaused(stopped);
        UpdateState();
    }

    private async Task PollAsync(long generation, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            int ticks = 0;
            while (await timer.WaitForNextTickAsync(token))
            {
                if (generation != _generation || _disposed || !IsConnected) return;
                if (!IsPaused && (IsPicking || _pickAwaitingSelection || (AutoRefresh && ++ticks >= 8)))
                {
                    ticks = 0;
                    await RefreshAsync();
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    private Task RunAsync() => _host?.LaunchAsync(false) ?? Task.CompletedTask;

    [RelayCommand]
    private Task DebugAsync() => _host?.LaunchAsync(true) ?? Task.CompletedTask;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_disposed || _refreshing || IsPropertyOperationRunning || _session is not { IsConnected: true, IsDebuggerPaused: false } session) return;
        var generation = _generation;
        _refreshing = true;
        ++_selection;
        ClearBindingExplanation("Refreshing the application's binding observation…");
        ClearAppearance("Refreshing the application. Appearance will refresh for the selected property.", invalidateElement: true);
        ClearLayout("Refreshing the application's layout observation…");
        try
        {
            var tree = await session.SnapshotAsync(cancellationToken: _poll?.Token ?? default);
            if (generation != _generation || _disposed || IsPaused) return;
            _revision = tree.Revision;
            _lastTreeTruncated = tree.Truncated;
            RebuildTree(tree.Nodes);
            UpdateDevToolsSnapshot(tree);
            Traces.Clear();
            foreach (var trace in tree.Traces)
            {
                Traces.Add(trace);
            }
            Status = tree.Status ?? (tree.Truncated ? $"Tree snapshot reached its limit ({InspectionTreeRequest.DefaultMaximumNodes:N0} elements, or half a second per window); some elements are omitted." : $"{tree.Nodes.Count} elements · {tree.Traces.Count} historical binding trace groups");
            await InspectAndHighlightSelectedAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation == _generation)
            {
                UpdateState();
                Status = exception.Message;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private IReadOnlyList<InspectionNode> _lastNodes = [];

    private void RebuildTree(IReadOnlyList<InspectionNode> nodes)
    {
        _lastNodes = nodes;
        var selectedId = SelectedNode?.Node.Id;
        _rebuilding = true;
        _preservingTreeSelection = true;
        try
        {
            var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var old in _nodes.Keys.Where(id => !ids.Contains(id)).ToArray()) _nodes.Remove(old);
            foreach (var node in nodes)
            {
                if (!_nodes.TryGetValue(node.Id, out var vm)) _nodes[node.Id] = vm = new(node);
                vm.Node = node;
            }
            var roots = new List<RuntimeNodeViewModel>();
            var children = new Dictionary<RuntimeNodeViewModel, List<RuntimeNodeViewModel>>();
            foreach (var node in nodes.Where(n => ShowLogicalTree || n.IsVisual))
            {
                string? parent = ShowLogicalTree ? node.LogicalParentId : node.ParentId;
                var vm = _nodes[node.Id];
                if (parent is not null && parent != node.Id && _nodes.TryGetValue(parent, out var owner))
                    (children.TryGetValue(owner, out var siblings) ? siblings : children[owner] = []).Add(vm);
                else roots.Add(vm);
            }
            // Only a list whose rows changed is touched. This runs on every automatic refresh, every two seconds: emptying and
            // refilling every list each time rebuilt the whole tree view, so a collapsed branch opened again and the keyboard
            // focus inside the tree was lost.
            static void Replace(ObservableCollection<RuntimeNodeViewModel> list, List<RuntimeNodeViewModel>? rows)
            {
                if (rows is null ? list.Count == 0 : list.SequenceEqual(rows)) return;
                list.Clear();
                if (rows is not null) foreach (var row in rows) list.Add(row);
            }
            foreach (var vm in _nodes.Values) Replace(vm.Children, children.GetValueOrDefault(vm));
            Replace(Tree, roots);
            SelectedNode = selectedId is not null && _nodes.TryGetValue(selectedId, out var selected) ? selected : null;
            if (SelectedNode == null)
            {
                Properties.Clear();
                Bindings.Clear();
                SelectedProperty = null;
                DataContextDescription = "";
                ClearLayout("Select an element to inspect its layout.");
                ClearAppearance("Select an element and property to inspect appearance.", invalidateElement: true);
                RefreshBindingDeclarations(available: false);
            }
        }
        finally
        {
            _rebuilding = false;
            _preservingTreeSelection = false;
        }
        RefreshSourceState();
    }

    partial void OnShowLogicalTreeChanged(bool value) => RebuildTree(_lastNodes);

    partial void OnSelectedNodeChanging(RuntimeNodeViewModel? oldValue, RuntimeNodeViewModel? newValue)
    {
        if (oldValue != null)
            oldValue.IsSelected = false;
        if (newValue != null)
            newValue.IsSelected = true;
    }

    partial void OnSelectedNodeChanged(RuntimeNodeViewModel? value)
    {
        _selection++;
        // TreeView reports a transient null selection while containers are
        // rebuilt. Preserve the property selection and draft until restoration.
        if (_preservingTreeSelection) return;
        ClearBindingExplanation("Select an element to inspect its bindings.");
        ClearAppearance("Select a property to inspect its appearance.", invalidateElement: true);
        Properties.Clear();
        Bindings.Clear();
        SelectedProperty = null;
        DataContextDescription = "";
        RefreshBindingDeclarations(available: false);
        ClearLayout(value is null ? "Select an element to inspect its layout." : "Reading the selected element's layout…");
        RefreshSourceState(clear: true);
        SelectBindingIssueCommand.NotifyCanExecuteChanged();
        if (!_rebuilding) InspectAndHighlightSelectedAsync().Forget(ReportFault);
    }

    private async Task InspectSelectedAsync()
    {
        if (_session is not { IsConnected: true, IsDebuggerPaused: false } session || SelectedNode == null) return;
        var generation = _generation;
        var selection = ++_selection;
        var revision = _revision;
        var id = SelectedNode.Node.Id;
        var operationEpoch = _bindingOperationEpoch;
        bool operationIdle = !IsPropertyOperationRunning && !IsSourceEditRunning;
        ClearBindingExplanation("Reading the selected element's bindings…");
        ClearAppearance("Reading the selected element's properties…", invalidateElement: true);
        LayoutDetails.Clear(_supportsLayout ? "Reading the selected element's layout…" : "This inspection agent does not provide layout details.");
        try
        {
            var result = await session.InspectAsync(new(revision, id), _poll?.Token ?? default);
            if (generation != _generation || selection != _selection || revision != _revision || SelectedNode?.Node.Id != id || IsPaused ||
                _disposed || !IsConnected || result.Revision != revision || result.NodeId != id) return;
            var selected = SelectedProperty;
            _updatingProperties = true;
            try
            {
                Properties.Clear();
                Bindings.Clear();
                foreach (var property in result.Properties)
                {
                    Properties.Add(property);
                    if (property.Binding != null)
                        Bindings.Add(property);
                }
                SelectedProperty = selected is null ? null : Properties.FirstOrDefault(p =>
                    p.PropertyId is not null && p.PropertyId == selected.PropertyId ||
                    p.PropertyId is null && p.Name == selected.Name && p.OwnerType == selected.OwnerType && p.OwnerAssembly == selected.OwnerAssembly);
            }
            finally
            {
                _updatingProperties = false;
            }
            RefreshValueChoices();
            _appearanceElementAvailable = result.Available;
            // Keep property/token updates flowing so source reviews can detect
            // changes, but do not revive a binding explanation across callbacks.
            _bindingObservationReady = result.Available && operationIdle && operationEpoch == _bindingOperationEpoch
                && !IsPropertyOperationRunning && !IsSourceEditRunning;
            _bindingObservationRevision = revision;
            RefreshPropertyEditSelection();
            RefreshBindingDeclarations(result.Available);
            DataContextDescription = result.DataContextType ?? "(null DataContext)";
            LayoutDetails.Apply(_supportsLayout && result.Available ? result.Layout : null,
                _supportsLayoutOverlay, !_supportsLayout ? "This inspection agent does not provide layout details." : result.Status ?? "Layout details are unavailable for this element.");
            if (!result.Available) Status = result.Status ?? "The element is no longer available. Refresh the tree.";
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (generation == _generation && selection == _selection)
            {
                ClearLayout("Layout could not be refreshed. " + exception.Message);
                ClearAppearance("Appearance could not be refreshed. " + exception.Message, invalidateElement: true);
                UpdateState();
                Status = exception.Message;
            }
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        ++_generation;
        ++_selection;
        BindingDeclarations.AdvanceEpoch();
        RefreshBindingDeclarations(available: false);
        ClearAppearance("Inspector disconnected. Connect and refresh to inspect appearance.", invalidateElement: true);
        SourceStatus = null;
        IsPropertyOperationRunning = false;
        _poll?.Cancel();
        _poll?.Dispose();
        _poll = null;
        var session = _session;
        _session = null;
        LayoutDetails.Clear("Inspector disconnected. Connect and refresh to observe current layout.");
        EndDevToolsSession();
        ResetHotReload();
        if (session != null)
        {
            if (_stateChanged != null) session.StateChanged -= _stateChanged;
            try
            {
                await session.DisposeAsync();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Status = "Inspector disconnected, but the session did not close cleanly: " + exception.Message;
            }
        }
        _stateChanged = null;
        _debugging = false;
        UpdateState();
    }

    /// <summary>For a request nobody awaits. Safe on any thread.</summary>
    private void ReportFault(Exception fault) => dispatcher.Post(() =>
    {
        if (!_disposed)
            Status = fault.Message;
    });

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync();
    }

    // ------------------------------------------------------------------ Binding diagnostics

    public BindingExplanationViewModel BindingExplanation { get; } = new();
    private bool _bindingObservationReady;
    private long _bindingObservationRevision;
    private long _bindingOperationEpoch;

    private void ClearBindingExplanation(string status)
    {
        _bindingObservationReady = false;
        BindingExplanation.Clear(status);
    }

    private void RefreshBindingExplanation()
    {
        if (_disposed || !IsConnected || IsPaused)
        {
            ClearBindingExplanation(IsPaused ? "Debugger paused. Resume and refresh to observe current bindings."
                : "Connect and select an element to observe its bindings.");
            return;
        }
        if (IsPropertyOperationRunning || IsSourceEditRunning || !_bindingObservationReady || _bindingObservationRevision != _revision)
        {
            BindingExplanation.Clear("Refresh or finish inspecting the selected element to observe its bindings.");
            return;
        }
        BindingExplanation.ExplainSelected(BindingDeclarations, Bindings.Count > 0, "This agent did not supply binding expression identities. A selected-binding explanation is unavailable.",
            item => Bindings.FirstOrDefault(value => value.PropertyId == item.PropertyId && value.Binding?.Sources?.BindingId == item.BindingId) is { } property
                ? (property.Binding, property.Value, property.ValueSource) : null);
    }

    // ------------------------------------------------------------------ Property value choices

    /// <summary>
    /// The values the selected property's type is known to take: an enumeration's names as the inspected application
    /// reports them, true and false, the named colours, font weights and so on. The value editor is a dropdown while there
    /// are any and the text box otherwise, both over <see cref="EditedValue"/>; validating and applying are the same for either.
    /// </summary>
    public EditableChoices ValueChoices => field ??= new(() => EditedValue, value => EditedValue = value);

    /// <summary>The selected property's values are colours, so the dropdown shows each beside its name.</summary>
    [ObservableProperty]
    public partial bool ValueChoicesAreColors { get; private set; }

    /// <summary>
    /// Offers the selected property's values. Not while a refresh replaces the property list: that clears the selection and
    /// puts it back, and emptying the dropdown in between would take the text from under the caret of someone typing in it.
    /// </summary>
    private void RefreshValueChoices()
    {
        var property = SelectedProperty is { CanEdit: true } or { CanWriteSource: true } ? SelectedProperty : null;
        bool colors = property is not null && PropertyValueChoices.IsColor(property.Type);
        // The swatches are drawn from the items' own text, so they are never on while the list holds anything but colours.
        if (!colors) ValueChoicesAreColors = false;
        ValueChoices.Replace(property is null ? [] : PropertyValueChoices.For(property.Type, property.StandardValues));
        if (colors) ValueChoicesAreColors = true;
    }

    // ------------------------------------------------------------------ Layout details

    private bool _supportsLayout, _supportsLayoutOverlay, _layoutWasPaused, _layoutWasConnected;
    public LayoutInspectorViewModel LayoutDetails => field ??= new(() => HighlightSelectedAsync().Forget(ReportFault));

    private void UpdateLayoutState()
    {
        bool resumed = IsConnected && !IsPaused && _layoutWasPaused;
        _supportsLayout = _session?.Hello?.Capabilities.Contains("layout") == true;
        _supportsLayoutOverlay = _session?.Hello?.Capabilities.Contains("layout-overlay") == true;
        if ((!IsConnected && _layoutWasConnected) || (IsPaused && !_layoutWasPaused))
        {
            ++_selection;
            _highlight?.Cancel();
        }
        if (!IsConnected) LayoutDetails.Clear("Layout unavailable: connect to a running application.");
        else if (IsPaused) LayoutDetails.Clear("Debugger paused. Resume and refresh to observe current layout.");
        else if (!_supportsLayout) LayoutDetails.Clear("This inspection agent does not provide layout details.");
        else if (_layoutWasPaused || !_layoutWasConnected) LayoutDetails.Clear("Select an element or refresh to observe its current layout.");
        _layoutWasConnected = IsConnected;
        _layoutWasPaused = IsPaused;
        // The target dispatcher cannot remove its frozen adorner while paused.
        // Clear it once execution resumes, even with automatic refresh disabled.
        if (resumed) HighlightSelectedAsync(clear: true).Forget(ReportFault);
    }

    private void ClearLayout(string status, bool hideOverlay = true)
    {
        LayoutDetails.Clear(!IsConnected ? "Layout unavailable: connect to a running application."
            : IsPaused ? "Debugger paused. Resume and refresh to observe current layout."
            : !_supportsLayout ? "This inspection agent does not provide layout details." : status);
        if (hideOverlay) HighlightSelectedAsync(clear: true).Forget(ReportFault);
    }

    // ------------------------------------------------------------------ Capture as preview data

    private long _captureEpoch;
    /// <summary>The review of the last capture. It outlives the selection and the session: the data was copied when it was captured.</summary>
    public LiveDataCaptureViewModel DataCapture { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CaptureAsPreviewDataCommand))]
    public partial bool IsCapturingData { get; set; }

    private bool CanCaptureAsPreviewData() => !_disposed && !IsCapturingData && IsConnected && !IsPaused && SelectedNode is not null
        && _host is ILiveDataCaptureHost && _session?.Hello?.Capabilities.Contains("data-capture") == true;

    /// <summary>Live XAML > Capture as preview data…: reads the selected element's DataContext from the running application and opens the review.</summary>
    [RelayCommand(CanExecute = nameof(CanCaptureAsPreviewData))]
    private async Task CaptureAsPreviewDataAsync()
    {
        if (!CanCaptureAsPreviewData() || _session is not { } session || SelectedNode is not { } selected || _host is not ILiveDataCaptureHost host) return;
        var generation = _generation;
        var epoch = ++_captureEpoch;
        var revision = _revision;
        var id = selected.Node.Id;
        bool Current() => generation == _generation && epoch == _captureEpoch && !_disposed;
        IsCapturingData = true;
        Status = "Capturing the selected element's data…";
        try
        {
            var token = _poll?.Token ?? default;
            var capture = await session.CaptureDataAsync(new(revision, id), token);
            if (!Current()) return;
            if (!capture.Available)
            {
                Status = capture.Status ?? "The data could not be captured. Refresh the tree and try again.";
                return;
            }
            if (capture.Root is null or { Kind: LiveDataKinds.Null })
            {
                Status = "The selected element's DataContext is null, so there is no data to capture.";
                return;
            }
            var (targets, problem) = await host.FindLiveDataTargetsAsync(capture.ViewTypes ?? [], capture.Root.Type, token);
            if (!Current()) return;
            DataCapture.Open(capture, targets, problem, host);
            Status = "Review the captured data, then save it as the view's preview data.";
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (Current()) Status = "The data could not be captured: " + exception.Message;
        }
        finally
        {
            if (epoch == _captureEpoch) IsCapturingData = false;
        }
    }

    /// <summary>Called with the source state, which follows every change of selection, connection and debugger pause.</summary>
    private void RefreshCaptureState() => CaptureAsPreviewDataCommand.NotifyCanExecuteChanged();

    // ------------------------------------------------------------------ Record UI test

    /// <summary>How long a pick for a check waits for a click in the app.</summary>
    public static readonly TimeSpan UiTestPickBudget = TimeSpan.FromMinutes(2);

    /// <summary>The session of the inspected app while it is connected, stopped in the debugger or not; null otherwise.</summary>
    internal IInspectionSession? UiTestRecordSession => !_disposed && _session is { IsConnected: true } session ? session : null;

    /// <summary>
    /// Starts Pick from app and waits for the element the user clicks there. Pressing Escape in the app, a pick outside the tree, the
    /// app going away or <paramref name="budget"/> running out ends it without an element; cancelling <paramref name="token"/> ends the
    /// pick in the app as well.
    /// </summary>
    internal async Task<UiTestRecordPick> PickForUiTestAsync(CancellationToken token, TimeSpan? budget = null)
    {
        var limit = budget ?? UiTestPickBudget;
        if (limit <= TimeSpan.Zero) return new(null, "No element was picked.");
        if (!IsConnected || IsPaused) return new(null, "No app is running with inspection. Start it with inspection, then add the check.");
        if (!CanPick()) return new(null, "This app's inspection agent cannot pick elements. Run it with inspection again.");
        var generation = _generation;
        var start = _selectedPickSequence;
        if (!IsPicking) await TogglePickingCommand.ExecuteAsync(null);
        if (!IsPicking) return new(null, PickStatus is { Length: > 0 } refused ? refused : "Picking could not start in the app.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(limit);
        try
        {
            while (true)
            {
                await Task.Delay(50, deadline.Token);
                if (generation != _generation || _disposed) return new(null, "The app disconnected before an element was picked.");
                if (_selectedPickSequence > start && SelectedNode is { } node) return new(node.Node.Id, "");
                if (!IsPicking && !_pickAwaitingSelection)
                    return new(null, PickStatus is { Length: > 0 } status && status != "Picking cancelled." ? status : "No element was picked.");
            }
        }
        catch (OperationCanceledException)
        {
            if (IsPicking && generation == _generation && !_disposed) await TogglePickingCommand.ExecuteAsync(null);
            return new(null, token.IsCancellationRequested ? "No element was picked." : "No element was picked in time. Add the check again when the app shows it.");
        }
    }
}
