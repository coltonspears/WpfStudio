using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

public enum StreamMode { None, Events, WebSocket, SignalR }

/// <summary>A server-sent event or a WebSocket message as the stream list shows it; expanded, JSON is indented.</summary>
public sealed partial class StreamEntryViewModel : ObservableObject
{
    private const int MaxPreview = 300;

    private StreamEntryViewModel(DateTimeOffset at, string kind, string id, string data, long size, string tone)
    {
        Time = at.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);
        Kind = kind;
        Id = id;
        Data = data;
        Tone = tone;
        SizeText = ApiResponseViewModel.FormatSize(size);
        var line = data.ReplaceLineEndings(" ");
        Preview = line.Length > MaxPreview ? line[..MaxPreview] + "…" : line;
    }

    public static StreamEntryViewModel From(SseEvent item) => new(item.ReceivedAt, item.Event, item.Id, item.Data, System.Text.Encoding.UTF8.GetByteCount(item.Data), "Redirect");

    public static StreamEntryViewModel From(WebSocketMessage message) => new(message.At,
        message.Direction switch { WebSocketDirection.Sent => "↑ Sent", WebSocketDirection.Received => message.IsBinary ? "↓ Binary" : "↓ Received", _ => "Connection" },
        "", message.Text + (message.Truncated ? Environment.NewLine + "(cut at " + WebSocketSession.MaxMessageBytes / (1024 * 1024) + " MB)" : ""), message.Size,
        message.Direction switch { WebSocketDirection.Sent => "Success", WebSocketDirection.Received => "Redirect", _ => "Error" });

    public string Time { get; }
    /// <summary>The event's type, or which way a message went.</summary>
    public string Kind { get; }
    public string Id { get; }
    public string Data { get; }
    public string Preview { get; }
    public string SizeText { get; }
    public string Tone { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Pretty))]
    public partial bool IsExpanded { get; set; }

    /// <summary>The data indented when it is JSON, worked out the first time the entry is expanded.</summary>
    public string Pretty => field ??= Indent(Data);

    internal static string Indent(string text)
    {
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return text;
        try
        {
            using var document = JsonDocument.Parse(text);
            return JsonSerializer.Serialize(document.RootElement, ApiJson.Readable);
        }
        catch (JsonException)
        {
            return text;
        }
    }
}

/// <summary>
/// A request's live stream: the events of a <c>text/event-stream</c> response as they arrive, or a WebSocket connection
/// with its message log and composer. Entries arrive on background threads and are shown in batches a few times a
/// second; the newest <see cref="StreamLog{T}.DefaultCapacity"/> are kept, with a count of those let go.
/// </summary>
public sealed partial class ApiStreamViewModel : ObservableObject
{
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(120);
    private readonly ApiClientViewModel _owner;
    private readonly ApiRequestTabViewModel _tab;
    private readonly TimeProvider _time;
    private readonly StreamLog<StreamEntryViewModel> _log = new();
    private readonly StreamInbox<StreamEntryViewModel> _inbox = new();
    private CancellationTokenSource? _flushing;
    private WebSocketSession? _session;
    private SseParser? _parser;
    // The event stream the reading thread started last, the one the UI has shown, and how the reading ended.
    private int _eventsGeneration;
    private int _shownGeneration;
    private volatile string? _eventsEnding;

    internal ApiStreamViewModel(ApiClientViewModel owner, ApiRequestTabViewModel tab, TimeProvider? time = null)
    {
        _owner = owner;
        _tab = tab;
        _time = time ?? TimeProvider.System;
    }

    public ObservableCollection<StreamEntryViewModel> Entries { get; } = [];
    public ObservableCollection<SavedMessage> SavedMessages { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEvents))]
    [NotifyPropertyChangedFor(nameof(IsWebSocket))]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectCommand))]
    [NotifyPropertyChangedFor(nameof(IsSignalR))]
    [NotifyPropertyChangedFor(nameof(CanChooseKind))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial StreamMode Mode { get; set; }

    /// <summary>Events are arriving, or the WebSocket is connected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectCommand))]
    public partial bool IsLive { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial string StateText { get; set; } = "";

    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveMessageCommand))]
    public partial string Message { get; set; } = "";

    [ObservableProperty]
    public partial bool MessageIsJson { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSavedMessageCommand))]
    public partial SavedMessage? SelectedSaved { get; set; }

    public bool IsEvents => Mode == StreamMode.Events;
    public bool IsWebSocket => Mode == StreamMode.WebSocket;
    public bool IsActive => Mode != StreamMode.None || IsHub || HubOffered;
    public bool CanSend => IsLive && IsWebSocket;
    public bool HasSavedMessages => SavedMessages.Count > 0;

    // ------------------------------------------------------------------ server-sent events

    /// <summary>
    /// Reads a <c>text/event-stream</c> body handed over by the sender, on its thread, until it ends, fails or Stop
    /// cancels it; a failure is kept for <see cref="EventsEnded"/> rather than thrown, so the events stay in view. The
    /// stream takes its place in the queue before the start is posted to the UI through <paramref name="started"/>, so
    /// the reset that showing it causes keeps whatever arrived first.
    /// </summary>
    internal async Task ReadEventsAsync(IProgress<ApiResponse> started, ApiResponse head, Stream stream, CancellationToken cancellationToken)
    {
        var generation = _inbox.Begin();
        var parser = _parser = new SseParser();
        _eventsEnding = null;
        Volatile.Write(ref _eventsGeneration, generation);
        started.Report(head);
        string ending;
        try
        {
            await foreach (var item in SseReader.ReadAsync(stream, parser, cancellationToken).ConfigureAwait(false)) _inbox.Post(generation, StreamEntryViewModel.From(item));
            ending = "The server ended the stream.";
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested && exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            ending = "Stopped.";
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or ObjectDisposedException)
        {
            ending = "The connection was lost: " + exception.Message;
        }
        _eventsEnding = ending;
    }

    /// <summary>
    /// On the UI thread, when the response's headers said it is an event stream. False when there is nothing to start:
    /// the stream is shown already, or it was let go because the tab closed.
    /// </summary>
    internal bool EventsStarted()
    {
        var generation = Volatile.Read(ref _eventsGeneration);
        if (generation == _shownGeneration || generation != _inbox.Generation) return false;
        _shownGeneration = generation;
        Reset(StreamMode.Events);
        IsLive = true;
        StateText = "Receiving events…";
        StartFlushing();
        return true;
    }

    /// <summary>On the UI thread, once the sender is done with the event stream. False when it had ended already.</summary>
    internal bool EventsEnded()
    {
        var generation = Volatile.Read(ref _eventsGeneration);
        if (generation != _shownGeneration || generation != _inbox.Generation || Mode != StreamMode.Events || !IsLive) return false;
        EndEvents(_eventsEnding ?? "The server ended the stream.");
        return true;
    }

    /// <summary>
    /// On the UI thread, when the send failed: ends a live event stream with <paramref name="ending"/>, keeping its
    /// events, and says whether there was one. A stream whose start was never shown is let go, for the failure to show.
    /// </summary>
    internal bool EventsFailed(string ending)
    {
        var generation = Volatile.Read(ref _eventsGeneration);
        if (generation != _shownGeneration)
        {
            _shownGeneration = generation;
            return false;
        }
        if (generation != _inbox.Generation || Mode != StreamMode.Events || !IsLive) return false;
        EndEvents(ending);
        return true;
    }

    private void EndEvents(string ending)
    {
        StopFlushing();
        IsLive = false;
        var retry = _parser?.Retry is { } wait ? $" The server asked clients to reconnect after {wait.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture)} s." : "";
        StateText = ending + retry;
    }

    // ------------------------------------------------------------------ WebSocket

    /// <summary>Connects the tab's WebSocket request, closing a connection it already has.</summary>
    internal async Task ConnectAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        await EndConnectionAsync(quiet: true);
        Reset(StreamMode.WebSocket);
        var generation = _inbox.Begin();
        StateText = "Connecting…";
        StartFlushing();
        try
        {
            var session = await _owner.Sender.ConnectWebSocketAsync(request, collection, environment, message => _inbox.Post(generation, StreamEntryViewModel.From(message)), cancellationToken);
            if (generation != _inbox.Generation)
            {
                await session.DisposeAsync();
                return;
            }
            _session = session;
            IsLive = true;
            StateText = "Connected to " + session.Address + (session.SubProtocol is { Length: > 0 } protocol ? " · " + protocol : "");
            WatchAsync(session).Forget(fault => _owner.Report("The connection could not be watched: " + fault.Message));
        }
        catch
        {
            StopFlushing();
            StateText = "Not connected";
            throw;
        }
    }

    // The session ends on its own when the server closes or the network drops.
    private async Task WatchAsync(WebSocketSession session)
    {
        await session.Completion;
        if (!ReferenceEquals(session, _session)) return;
        Flush();
        _session = null;
        IsLive = false;
        StateText = session.Ending;
        StopFlushing();
        await session.DisposeAsync();
    }

    private bool CanDisconnect() => IsLive && (IsWebSocket || IsSignalR);

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private Task DisconnectAsync() => EndConnectionAsync(quiet: false);

    internal async Task EndConnectionAsync(bool quiet)
    {
        if (await EndHubAsync(quiet)) return;
        if (_session is not { } session) return;
        _session = null;
        IsLive = false;
        StateText = "Disconnecting…";
        await session.CloseAsync();
        Flush();
        StopFlushing();
        StateText = "Disconnected";
        if (!quiet) _owner.Report("Disconnected from " + session.Address);
    }

    /// <summary>The tab closed or the client is shutting down: the connection and the stream end.</summary>
    internal Task CloseAsync()
    {
        _inbox.Begin();
        if (Mode == StreamMode.Events && IsLive) EndEvents("Stopped.");
        else StopFlushing();
        return EndConnectionAsync(quiet: true);
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (_session is not { } session)
        {
            _owner.Report("Connect first: the Send button connects a ws:// or wss:// address.");
            return;
        }
        var text = _owner.ResolveVariables(_tab, Message);
        if (MessageIsJson)
        {
            try
            {
                using var _ = JsonDocument.Parse(text);
            }
            catch (JsonException exception)
            {
                _owner.Report("The message is not valid JSON: " + exception.Message);
                return;
            }
        }
        try
        {
            await session.SendTextAsync(text, _owner.Lifetime);
        }
        catch (ApiRequestException exception)
        {
            _owner.Report(exception.Message);
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private void FormatMessage()
    {
        var indented = StreamEntryViewModel.Indent(Message);
        if (ReferenceEquals(indented, Message))
        {
            _owner.Report("The message is not a JSON object or array.");
            return;
        }
        Message = indented;
        MessageIsJson = true;
    }

    private bool CanSaveMessage() => Message.Trim().Length > 0;

    /// <summary>Keeps the message with the request, to send again; it is saved with the request.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveMessage))]
    private async Task SaveMessageAsync()
    {
        if (Message.Trim().Length == 0) return;
        var suggested = Message.Trim().ReplaceLineEndings(" ");
        var name = await _owner.PromptAsync("Save message", "Name the message. It is kept with this request and saved when the request is saved.", suggested.Length > 40 ? suggested[..40] : suggested);
        if (string.IsNullOrWhiteSpace(name)) return;
        var saved = new SavedMessage { Name = name.Trim(), Text = Message, IsJson = MessageIsJson };
        SavedMessages.Add(saved);
        SelectedSaved = saved;
        OnPropertyChanged(nameof(HasSavedMessages));
        _owner.Messenger.Send(new RequestMessagesEditedMessage(this));
    }

    private bool CanDeleteSavedMessage() => SelectedSaved is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteSavedMessage))]
    private void DeleteSavedMessage()
    {
        if (SelectedSaved is not { } saved) return;
        SavedMessages.Remove(saved);
        SelectedSaved = null;
        OnPropertyChanged(nameof(HasSavedMessages));
        _owner.Messenger.Send(new RequestMessagesEditedMessage(this));
    }

    partial void OnSelectedSavedChanged(SavedMessage? value)
    {
        if (value is null) return;
        Message = value.Text;
        MessageIsJson = value.IsJson;
    }

    internal void LoadMessages(IEnumerable<SavedMessage>? messages)
    {
        SavedMessages.Clear();
        var (plain, hub) = SignalRRequestSettings.Split(messages);
        foreach (var message in plain) SavedMessages.Add(ApiJson.Clone(message));
        OnPropertyChanged(nameof(HasSavedMessages));
        LoadHub(hub);
    }

    /// <summary>The saved WebSocket messages, and the hub's settings as one more when the request has any.</summary>
    internal List<SavedMessage>? MessagesModel()
    {
        var messages = SavedMessages.Select(ApiJson.Clone).ToList();
        if (HubModel() is { } hub) messages.Add(hub);
        return messages.Count == 0 ? null : messages;
    }

    // ------------------------------------------------------------------ the list

    [RelayCommand]
    private void Stop()
    {
        if (IsWebSocket || IsSignalR) DisconnectCommand.Execute(null);
        else _tab.SendCancelCommand.Execute(null);
    }

    [RelayCommand]
    private void Clear()
    {
        _inbox.Take();
        ClearShown();
    }

    // Not the queue: a reset as a stream starts must keep what the stream sent before the UI learnt of it.
    private void ClearShown()
    {
        _log.Clear();
        Entries.Clear();
        UpdateCount();
    }

    partial void OnFilterChanged(string value) => Refilter();

    private void Reset(StreamMode mode)
    {
        ClearShown();
        Filter = "";
        Mode = mode;
    }

    private void StartFlushing()
    {
        StopFlushing();
        var flushing = _flushing = CancellationTokenSource.CreateLinkedTokenSource(_owner.Lifetime);
        FlushLoopAsync(flushing.Token).Forget(fault => _owner.Report("The stream could not be shown: " + fault.Message));
    }

    private void StopFlushing()
    {
        _flushing?.Cancel();
        _flushing?.Dispose();
        _flushing = null;
        Flush();
    }

    // Runs on the UI thread: it is started there, and WaitForNextTickAsync resumes where it was awaited.
    private async Task FlushLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(FlushInterval, _time);
        try
        {
            // No ConfigureAwait(false): Flush() must run on the UI thread (CA2007 intentionally off).
            while (await timer.WaitForNextTickAsync(cancellationToken))
                Flush();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Flush()
    {
        if (_inbox.IsEmpty) return;
        var batch = _inbox.Take();
        if (batch.Count == 0) return;
        var filter = Filter.Trim();
        var terms = SplitFilterTerms(filter);
        // A burst larger than the list holds is laid out once, from the log, instead of entry by entry.
        var rebuild = batch.Count > 200;
        foreach (var entry in batch)
        {
            NoteTarget(entry);
            if (_log.Add(entry, out var removed) && !rebuild && removed is not null && Entries.Count > 0 && ReferenceEquals(Entries[0], removed))
                Entries.RemoveAt(0);
            if (!rebuild && MatchesTerms(entry, terms))
                Entries.Add(entry);
        }
        if (rebuild)
            Refilter();
        else
            UpdateCount(filter);
    }

    private void Refilter()
    {
        var filter = Filter.Trim();
        var terms = SplitFilterTerms(filter);
        Entries.Clear();
        foreach (var entry in _log.Items())
        {
            if (MatchesTerms(entry, terms))
                Entries.Add(entry);
        }
        UpdateCount(filter);
    }

    private static string[] SplitFilterTerms(string filter) =>
        filter.Length == 0 ? [] : filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private bool MatchesTerms(StreamEntryViewModel entry, string[] terms)
    {
        if (!MatchesHub(entry))
            return false;

        foreach (var word in terms)
        {
            if (!entry.Kind.Contains(word, StringComparison.OrdinalIgnoreCase)
                && !entry.Id.Contains(word, StringComparison.OrdinalIgnoreCase)
                && !entry.Data.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private void UpdateCount(string? trimmedFilter = null)
    {
        var filter = trimmedFilter ?? Filter.Trim();
        var noun = IsWebSocket || IsSignalR ? "message" : "event";
        var total = _log.Total;
        var text = total == 1 ? "1 " + noun : total.ToString("N0", CultureInfo.CurrentCulture) + " " + noun + "s";
        if (filter.Length > 0) text = Entries.Count.ToString("N0", CultureInfo.CurrentCulture) + " shown of " + text;
        if (_log.Dropped > 0) text += $" · the oldest {_log.Dropped.ToString("N0", CultureInfo.CurrentCulture)} let go";
        CountText = total == 0 ? "" : text;
    }
}
