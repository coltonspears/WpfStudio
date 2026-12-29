using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.Features.Inspection;

public sealed partial class RuntimeNodeViewModel(InspectionNode node) : ObservableObject, Behaviors.ITreeRow
{
    System.Collections.IEnumerable Behaviors.ITreeRow.ChildRows => Children;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Label))] public partial InspectionNode Node { get; set; } = node;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public ObservableCollection<RuntimeNodeViewModel> Children { get; } = [];
    public string Label => Node.Type.Split('.').Last() + (string.IsNullOrEmpty(Node.Name) ? "" : " #" + Node.Name) +
        (string.IsNullOrEmpty(Node.WindowTitle) ? "" : " · " + Node.WindowTitle);
}

/// <summary>Inspection of an application's actual objects, independent of the preview host.</summary>
public sealed partial class InspectionViewModel(IUiDispatcher dispatcher) : ObservableObject, IAsyncDisposable
{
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
    [ObservableProperty] public partial RuntimeNodeViewModel? SelectedNode { get; set; }
    [ObservableProperty] public partial InspectionProperty? SelectedProperty { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "Launch a WPF project with inspection to observe its actual UI and bindings.";
    [ObservableProperty] public partial string SessionDescription { get; set; } = "No running application connected";
    [ObservableProperty] public partial string DataContextDescription { get; set; } = "";
    [ObservableProperty] public partial bool IsConnected { get; set; }
    /// <summary>An application is connected, or one that was launched is waited for: there is something to disconnect.</summary>
    [ObservableProperty] public partial bool HasSession { get; private set; }
    [ObservableProperty] public partial bool IsPaused { get; set; }
    [ObservableProperty] public partial bool AutoRefresh { get; set; } = true;
    [ObservableProperty] public partial bool ShowLogicalTree { get; set; }
    public string Freshness => IsPaused ? "Debugger paused · last snapshot; inspection resumes when execution continues"
        : !IsConnected ? Tree.Count == 0 ? "" : "Disconnected · displayed observations are from the last snapshot" : "Running application · live observations and temporary property edits";

    public async Task AttachAsync(IInspectionSession session, bool debugging = false, CancellationToken cancellationToken = default)
    {
        var disconnect = DisconnectAsync();
        var replacing = _generation;
        await disconnect;
        if (_disposed || replacing != _generation) { await session.DisposeAsync(); return; }
        _session = session; _debugging = debugging;
        var generation = ++_generation;
        _poll = new CancellationTokenSource();
        var token = _poll.Token;
        Tree.Clear(); _nodes.Clear(); _lastNodes = []; _revision = 0;
        Properties.Clear(); Bindings.Clear(); Traces.Clear(); SelectedNode = null;
        ResetDevTools();
        SessionDescription = "Waiting for the launched application…";
        HasSession = true;
        _stateChanged = () => dispatcher.Post(() => { if (generation == _generation && ReferenceEquals(_session, session)) UpdateState(); });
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
            if (generation == _generation) { UpdateState(); Status = "Inspection unavailable: " + exception.Message; }
        }
    }

    private void UpdateState()
    {
        IsConnected = _session?.IsConnected == true;
        IsPaused = _session?.IsDebuggerPaused == true;
        Status = _session?.Status ?? "Inspector disconnected. The application keeps running.";
        OnPropertyChanged(nameof(Freshness));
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
    [RelayCommand] private Task RunAsync() => _host?.LaunchAsync(false) ?? Task.CompletedTask;
    [RelayCommand] private Task DebugAsync() => _host?.LaunchAsync(true) ?? Task.CompletedTask;
    [RelayCommand] private async Task RefreshAsync()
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
            Traces.Clear(); foreach (var trace in tree.Traces) Traces.Add(trace);
            Status = tree.Status ?? (tree.Truncated ? $"Tree snapshot reached its limit ({InspectionTreeRequest.DefaultMaximumNodes:N0} elements, or half a second per window); some elements are omitted." : $"{tree.Nodes.Count} elements · {tree.Traces.Count} historical binding trace groups");
            await InspectAndHighlightSelectedAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (generation == _generation) { UpdateState(); Status = exception.Message; } }
        finally { _refreshing = false; }
    }
    private IReadOnlyList<InspectionNode> _lastNodes = [];
    private void RebuildTree(IReadOnlyList<InspectionNode> nodes)
    {
        _lastNodes = nodes;
        var selectedId = SelectedNode?.Node.Id;
        _rebuilding = true; _preservingTreeSelection = true;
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
                Properties.Clear(); Bindings.Clear(); SelectedProperty = null; DataContextDescription = "";
                ClearLayout("Select an element to inspect its layout.");
                ClearAppearance("Select an element and property to inspect appearance.", invalidateElement: true);
                RefreshBindingDeclarations(available: false);
            }
        }
        finally { _rebuilding = false; _preservingTreeSelection = false; }
        RefreshSourceState();
    }
    partial void OnShowLogicalTreeChanged(bool value) => RebuildTree(_lastNodes);
    partial void OnSelectedNodeChanging(RuntimeNodeViewModel? oldValue, RuntimeNodeViewModel? newValue)
    { if (oldValue != null) oldValue.IsSelected = false; if (newValue != null) newValue.IsSelected = true; }
    partial void OnSelectedNodeChanged(RuntimeNodeViewModel? value)
    {
        _selection++;
        // TreeView reports a transient null selection while containers are
        // rebuilt. Preserve the property selection and draft until restoration.
        if (_preservingTreeSelection) return;
        ClearBindingExplanation("Select an element to inspect its bindings.");
        ClearAppearance("Select a property to inspect its appearance.", invalidateElement: true);
        Properties.Clear(); Bindings.Clear(); SelectedProperty = null; DataContextDescription = "";
        RefreshBindingDeclarations(available: false);
        ClearLayout(value is null ? "Select an element to inspect its layout." : "Reading the selected element's layout…");
        RefreshSourceState(clear: true);
        SelectBindingIssueCommand.NotifyCanExecuteChanged();
        if (!_rebuilding) InspectAndHighlightSelectedAsync().Forget(ReportFault);
    }
    private async Task InspectSelectedAsync()
    {
        if (_session is not { IsConnected: true, IsDebuggerPaused: false } session || SelectedNode == null) return;
        var generation = _generation; var selection = ++_selection; var revision = _revision; var id = SelectedNode.Node.Id;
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
                Properties.Clear(); Bindings.Clear();
                foreach (var property in result.Properties) { Properties.Add(property); if (property.Binding != null) Bindings.Add(property); }
                SelectedProperty = selected is null ? null : Properties.FirstOrDefault(p =>
                    p.PropertyId is not null && p.PropertyId == selected.PropertyId ||
                    p.PropertyId is null && p.Name == selected.Name && p.OwnerType == selected.OwnerType && p.OwnerAssembly == selected.OwnerAssembly);
            }
            finally { _updatingProperties = false; }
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
                UpdateState(); Status = exception.Message;
            }
        }
    }
    [RelayCommand] private async Task DisconnectAsync()
    {
        ++_generation; ++_selection;
        BindingDeclarations.AdvanceEpoch();
        RefreshBindingDeclarations(available: false);
        ClearAppearance("Inspector disconnected. Connect and refresh to inspect appearance.", invalidateElement: true);
        SourceStatus = null;
        IsPropertyOperationRunning = false;
        _poll?.Cancel(); _poll?.Dispose(); _poll = null;
        var session = _session; _session = null;
        HasSession = false;
        LayoutDetails.Clear("Inspector disconnected. Connect and refresh to observe current layout.");
        EndDevToolsSession();
        ResetHotReload();
        if (session != null)
        {
            if (_stateChanged != null) session.StateChanged -= _stateChanged;
            try { await session.DisposeAsync(); }
            catch (Exception exception) when (exception is not OutOfMemoryException) { Status = "Inspector disconnected, but the session did not close cleanly: " + exception.Message; }
        }
        _stateChanged = null; _debugging = false;
        UpdateState();
    }
    /// <summary>For a request nobody awaits. Safe on any thread.</summary>
    private void ReportFault(Exception fault) => dispatcher.Post(() => { if (!_disposed) Status = fault.Message; });
    public async ValueTask DisposeAsync() { if (_disposed) return; _disposed = true; await DisconnectAsync(); }
}
