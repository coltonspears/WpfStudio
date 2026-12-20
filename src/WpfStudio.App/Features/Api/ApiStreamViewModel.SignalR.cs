using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>A hub message, an invocation sent, or a step of connecting, as the stream list shows it.</summary>
public sealed partial class StreamEntryViewModel
{
    /// <summary>The hub method the entry is about: the one the hub called, or the one an answer belongs to; empty for the rest.</summary>
    public string Target { get; private init; } = "";
    public bool IsPing { get; private init; }

    public static StreamEntryViewModel From(SignalREvent item)
    {
        var target = item.Target ?? "";
        var (kind, tone) = item.Kind switch
        {
            SignalREventKind.Sent => ("↑ " + (target.Length > 0 ? target : "Sent"), "Success"),
            SignalREventKind.Invocation => ("↓ " + target, "Redirect"),
            SignalREventKind.StreamItem => ("↓ Item" + (target.Length > 0 ? " of " + target : ""), "Redirect"),
            SignalREventKind.Result => ("✓ Result" + (target.Length > 0 ? " of " + target : ""), "Success"),
            SignalREventKind.Error => ("✗ Error" + (target.Length > 0 ? " from " + target : ""), "Error"),
            SignalREventKind.Ping => ("↓ Ping", "Redirect"),
            SignalREventKind.PingSent => ("↑ Ping", "Success"),
            SignalREventKind.Close => ("Closed by the hub", "Error"),
            SignalREventKind.Unreadable => ("Unreadable", "ClientError"),
            _ => ("Connection", "Error"),
        };
        return new(item.At, kind, item.InvocationId ?? "", item.Text, System.Text.Encoding.UTF8.GetByteCount(item.Text), tone)
        {
            Target = target,
            IsPing = item.Kind is SignalREventKind.Ping or SignalREventKind.PingSent,
        };
    }
}

/// <summary>
/// A SignalR hub as the third kind of stream: the request connects to the hub at its address, the log shows each step
/// and every message, and the Invoke row calls the hub's methods. The kind, the negotiation choice, the pings choice and
/// the methods used with their last arguments are kept with the request.
/// </summary>
public sealed partial class ApiStreamViewModel
{
    public const string AllTargets = "All targets";
    private const int MaxTargets = 200;
    private readonly List<SignalRRememberedMethod> _remembered = [];
    private readonly List<SignalRInvocation> _streams = [];
    private readonly HashSet<string> _seenTargets = new(StringComparer.Ordinal) { AllTargets };
    private SignalRSession? _hub;
    private bool _loadingHub;

    /// <summary>The request is a SignalR hub: Send connects to it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(CanChooseKind))]
    [NotifyPropertyChangedFor(nameof(ShowHubOffer))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial bool IsHub { get; set; }

    /// <summary>A plain send to the address was answered as a hub answers: the kind is offered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(CanChooseKind))]
    [NotifyPropertyChangedFor(nameof(ShowHubOffer))]
    public partial bool HubOffered { get; set; }

    [ObservableProperty]
    public partial bool SkipNegotiation { get; set; }

    [ObservableProperty]
    public partial bool ShowPings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInvoke))]
    [NotifyCanExecuteChangedFor(nameof(InvokeCommand))]
    public partial string HubMethod { get; set; } = "";

    [ObservableProperty]
    public partial string HubArguments { get; set; } = "[]";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInvoke))]
    [NotifyPropertyChangedFor(nameof(HasArgumentsError))]
    [NotifyCanExecuteChangedFor(nameof(InvokeCommand))]
    public partial string ArgumentsError { get; set; } = "";

    [ObservableProperty]
    public partial SignalRInvokeMode InvokeMode { get; set; }

    [ObservableProperty]
    public partial string TargetFilter { get; set; } = AllTargets;

    /// <summary>Said under the hub's settings when the access token went in the address.</summary>
    [ObservableProperty]
    public partial string AccessTokenNote { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelStreamCommand))]
    public partial bool HasRunningStream { get; set; }

    public ObservableCollection<string> HubMethods { get; } = [];
    /// <summary>"All targets", then every method the hub called or answered for, in the order first seen.</summary>
    public ObservableCollection<string> HubTargets { get; } = [AllTargets];
    public IReadOnlyList<Choice<bool>> StreamKinds { get; } = [new(false, "WebSocket or event stream"), new(true, "SignalR hub")];

    public IReadOnlyList<Choice<SignalRInvokeMode>> InvokeModes { get; } =
        [new(SignalRInvokeMode.WaitForResult, "Wait for the result"), new(SignalRInvokeMode.SendWithoutWaiting, "Send without waiting"), new(SignalRInvokeMode.Stream, "Stream results")];

    public bool IsSignalR => Mode == StreamMode.SignalR;
    public bool CanChooseKind => IsHub || HubOffered || Mode is StreamMode.WebSocket or StreamMode.SignalR;
    public bool ShowHubOffer => HubOffered && !IsHub;
    public bool HasArgumentsError => ArgumentsError.Length > 0;
    public bool CanInvoke => _hub is not null && IsLive && HubMethod.Trim().Length > 0 && ArgumentsError.Length == 0;
    /// <summary>The hub connection ended or failed: Reconnect connects again.</summary>
    public bool CanReconnect => IsHub && _hub is null;
    public string EmptyText => IsHub && Mode == StreamMode.None ? "Connect (Ctrl+Enter) to negotiate with the hub, connect and shake hands. Each step and every message show here." : "Nothing yet. Events and messages show here as they arrive.";

    /// <summary>How often a ping is sent and how long the hub may stay silent; settable so tests need not wait.</summary>
    internal TimeSpan HubKeepAlive { get; set; } = TimeSpan.FromSeconds(15);
    internal TimeSpan HubServerTimeout { get; set; } = TimeSpan.FromSeconds(30);

    // ------------------------------------------------------------------ connecting

    /// <summary>Negotiates with the tab's hub, connects and shakes hands, closing a connection it already has.</summary>
    internal async Task ConnectHubAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        await EndConnectionAsync(quiet: true);
        Reset(StreamMode.SignalR);
        ResetTargets();
        var generation = _inbox.Begin();
        StateText = "Connecting to the hub…";
        AccessTokenNote = "";
        StartFlushing();
        try
        {
            var options = new SignalRConnectOptions { SkipNegotiation = SkipNegotiation, KeepAliveInterval = HubKeepAlive, ServerTimeout = HubServerTimeout };
            var session = await SignalRSession.ConnectAsync(_owner.Sender, request, collection, environment, options, item => _inbox.Post(generation, StreamEntryViewModel.From(item)), cancellationToken);
            if (generation != _inbox.Generation)
            {
                await session.DisposeAsync();
                return;
            }
            _hub = session;
            IsLive = true;
            StateText = "Connected to the hub at " + session.Address;
            AccessTokenNote = session.SentAccessToken ? "The access token was sent in the address as access_token, which is how SignalR sends it over WebSockets." : "";
            HubStateChanged();
            WatchHubAsync(session).Forget(fault => _owner.Report("The hub connection could not be watched: " + fault.Message));
        }
        catch
        {
            StopFlushing();
            StateText = "Not connected";
            HubStateChanged();
            throw;
        }
    }

    // The session ends on its own when the hub closes, the network drops or the hub goes silent.
    private async Task WatchHubAsync(SignalRSession session)
    {
        await session.Completion;
        if (!ReferenceEquals(session, _hub)) return;
        Flush();
        _hub = null;
        IsLive = false;
        StateText = session.Ending;
        StopFlushing();
        ForgetStreams();
        HubStateChanged();
        await session.DisposeAsync();
    }

    /// <summary>Closes the hub connection, if there is one: true when there was.</summary>
    private async Task<bool> EndHubAsync(bool quiet)
    {
        if (_hub is not { } hub) return false;
        _hub = null;
        IsLive = false;
        StateText = "Disconnecting…";
        HubStateChanged();
        await hub.CloseAsync();
        Flush();
        StopFlushing();
        ForgetStreams();
        StateText = "Disconnected";
        if (!quiet) _owner.Report("Disconnected from the hub at " + hub.Address);
        return true;
    }

    private void HubStateChanged()
    {
        OnPropertyChanged(nameof(CanInvoke));
        OnPropertyChanged(nameof(CanReconnect));
        InvokeCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsLiveChanged(bool value) => HubStateChanged();

    partial void OnModeChanged(StreamMode value)
    {
        OnPropertyChanged(nameof(IsSignalR));
        OnPropertyChanged(nameof(CanChooseKind));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private void Reconnect() => _tab.SendCommand.Execute(null);

    /// <summary>"Connect as a SignalR hub" where a plain send was answered by one.</summary>
    [RelayCommand]
    private void UseHub()
    {
        // An address that was the negotiate endpoint becomes the hub's own.
        var address = _tab.UrlText.TrimEnd();
        if (address.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase)) _tab.UrlText = address[..^"/negotiate".Length];
        IsHub = true;
        _tab.SendCommand.Execute(null);
    }

    /// <summary>On the UI thread, when a plain send came back as a hub's answer.</summary>
    internal void OfferHub() => HubOffered = true;

    partial void OnIsHubChanged(bool value)
    {
        if (!value && _hub is not null)
        {
            EndConnectionAsync(quiet: true).Forget(fault => _owner.Report("The hub connection could not be closed: " + fault.Message));
        }
        HubStateChanged();
        _owner.Messenger.Send(new RequestStreamKindChangedMessage(this));
        HubEdited();
    }

    partial void OnSkipNegotiationChanged(bool value) => HubEdited();

    partial void OnShowPingsChanged(bool value)
    {
        Refilter();
        HubEdited();
    }

    partial void OnTargetFilterChanged(string value) => Refilter();

    private void HubEdited()
    {
        if (!_loadingHub)
        {
            _owner.Messenger.Send(new RequestMessagesEditedMessage(this));
        }
    }

    // ------------------------------------------------------------------ invoking

    partial void OnHubMethodChanged(string value)
    {
        // A method used before brings back the arguments it was last invoked with.
        var name = value.Trim();
        if (_remembered.FirstOrDefault(method => method.Name == name) is { } known && known.Arguments != HubArguments) HubArguments = known.Arguments;
    }

    partial void OnHubArgumentsChanged(string value) => CheckArguments();

    // Variables are filled in first, so [{{count}}] is checked as it will be sent.
    private void CheckArguments() =>
        ArgumentsError = SignalRProtocol.TryReadArguments(_owner.ResolveVariables(_tab, HubArguments), out _, out var error) ? "" : error;

    [RelayCommand(CanExecute = nameof(CanInvoke))]
    private async Task InvokeAsync()
    {
        if (_hub is not { } hub)
        {
            _owner.Report("Connect first: Connect negotiates with the hub and opens the connection.");
            return;
        }
        var method = _owner.ResolveVariables(_tab, HubMethod).Trim();
        if (!SignalRProtocol.TryReadArguments(_owner.ResolveVariables(_tab, HubArguments), out var arguments, out var error))
        {
            ArgumentsError = error;
            return;
        }
        try
        {
            var invocation = await hub.InvokeAsync(method, arguments, InvokeMode, _owner.Lifetime);
            Remember(HubMethod.Trim(), HubArguments);
            if (invocation.Mode == SignalRInvokeMode.Stream) TrackStreamAsync(invocation).Forget(fault => _owner.Report("The stream could not be followed: " + fault.Message));
        }
        catch (ApiRequestException exception)
        {
            _owner.Report(exception.Message);
        }
        catch (ObjectDisposedException)
        {
            _owner.Report("The connection is closed. Connect again to invoke the hub.");
        }
        catch (OperationCanceledException) { }
    }

    // Runs on the UI thread, where it was started: the await resumes there.
    private async Task TrackStreamAsync(SignalRInvocation invocation)
    {
        _streams.Add(invocation);
        HasRunningStream = true;
        await invocation.Completion;
        _streams.Remove(invocation);
        HasRunningStream = _streams.Count > 0;
    }

    /// <summary>Cancels the newest stream still running.</summary>
    [RelayCommand(CanExecute = nameof(HasRunningStream))]
    private async Task CancelStreamAsync()
    {
        if (_hub is not { } hub || _streams.LastOrDefault(stream => stream.IsRunning) is not { Id: { } id }) return;
        try
        {
            await hub.CancelStreamAsync(id, _owner.Lifetime);
        }
        catch (ApiRequestException exception)
        {
            _owner.Report(exception.Message);
        }
        catch (ObjectDisposedException)
        {
            _owner.Report("The connection is closed.");
        }
        catch (OperationCanceledException) { }
    }

    private void ForgetStreams()
    {
        _streams.Clear();
        HasRunningStream = false;
    }

    private void Remember(string method, string arguments)
    {
        if (method.Length == 0) return;
        var unchanged = _remembered.Count > 0 && _remembered[0].Name == method && _remembered[0].Arguments == arguments;
        SignalRRequestSettings.Remember(_remembered, method, arguments);
        // Added, not reordered: moving the item the editable box shows could clear what it shows.
        if (!HubMethods.Contains(method)) HubMethods.Insert(0, method);
        while (HubMethods.Count > SignalRRequestSettings.MaxMethods) HubMethods.RemoveAt(HubMethods.Count - 1);
        if (!unchanged) HubEdited();
    }

    [RelayCommand]
    private void CopyEntry(StreamEntryViewModel? entry)
    {
        if (entry is not null) _owner.CopyText(entry.Pretty, "Copied the entry");
    }

    // ------------------------------------------------------------------ the log

    private void NoteTarget(StreamEntryViewModel entry)
    {
        if (entry.Target.Length == 0 || HubTargets.Count > MaxTargets || !_seenTargets.Add(entry.Target))
            return;
        HubTargets.Add(entry.Target);
    }

    /// <summary>Shows hub events as though they had just arrived on the connection: how the tests reach the log.</summary>
    internal void ShowHubEvents(IEnumerable<SignalREvent> events)
    {
        if (Mode != StreamMode.SignalR) Reset(StreamMode.SignalR);
        var generation = _inbox.Generation;
        foreach (var item in events) _inbox.Post(generation, StreamEntryViewModel.From(item));
        Flush();
    }

    private void ResetTargets()
    {
        TargetFilter = AllTargets;
        _seenTargets.Clear();
        _seenTargets.Add(AllTargets);
        while (HubTargets.Count > 1)
            HubTargets.RemoveAt(HubTargets.Count - 1);
    }

    private bool MatchesHub(StreamEntryViewModel entry) =>
        (ShowPings || !entry.IsPing) && (TargetFilter is AllTargets or null or "" || entry.Target == TargetFilter);

    // ------------------------------------------------------------------ kept with the request

    private void LoadHub(SignalRRequestSettings? settings)
    {
        _loadingHub = true;
        try
        {
            _remembered.Clear();
            _remembered.AddRange((settings?.Methods ?? []).Where(method => method.Name.Trim().Length > 0).Take(SignalRRequestSettings.MaxMethods)
                .Select(method => new SignalRRememberedMethod { Name = method.Name.Trim(), Arguments = method.Arguments ?? "" }));
            HubMethods.Clear();
            foreach (var method in _remembered) HubMethods.Add(method.Name);
            IsHub = settings?.IsHub ?? false;
            SkipNegotiation = settings?.SkipNegotiation ?? false;
            ShowPings = settings?.ShowPings ?? false;
            HubMethod = _remembered.FirstOrDefault()?.Name ?? "";
            HubArguments = _remembered.FirstOrDefault()?.Arguments ?? "[]";
        }
        finally
        {
            _loadingHub = false;
        }
    }

    private SavedMessage? HubModel()
    {
        var settings = new SignalRRequestSettings
        {
            IsHub = IsHub, SkipNegotiation = SkipNegotiation, ShowPings = ShowPings,
            Methods = _remembered.Select(method => new SignalRRememberedMethod { Name = method.Name, Arguments = method.Arguments }).ToList(),
        };
        return settings.IsEmpty ? null : settings.ToSavedMessage();
    }
}
