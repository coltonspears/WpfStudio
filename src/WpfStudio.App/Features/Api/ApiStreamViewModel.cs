using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

public enum StreamMode { None, Events, WebSocket }

/// <summary>A server-sent event or a WebSocket message as the stream list shows it; expanded, JSON is indented.</summary>
public sealed partial class StreamEntryViewModel : ObservableObject
{
    private const int MaxPreview = 300;
    private string? _pretty;

    private StreamEntryViewModel(DateTimeOffset at, string kind, string id, string data, long size, string tone)
    {
        Time = at.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);
        Kind = kind; Id = id; Data = data; Tone = tone;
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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Pretty))] public partial bool IsExpanded { get; set; }

    /// <summary>The data indented when it is JSON, worked out the first time the entry is expanded.</summary>
    public string Pretty => _pretty ??= Indent(Data);

    internal static string Indent(string text)
    {
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return text;
        try
        {
            using var document = JsonDocument.Parse(text);
            return JsonSerializer.Serialize(document.RootElement, ApiJson.Readable);
        }
        catch (JsonException) { return text; }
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
    private readonly StreamLog<StreamEntryViewModel> _log = new();
    private readonly ConcurrentQueue<StreamEntryViewModel> _pending = new();
    private CancellationTokenSource? _flushing;
    private WebSocketSession? _session;
    private SseParser? _parser;
    private int _generation;

    internal ApiStreamViewModel(ApiClientViewModel owner, ApiRequestTabViewModel tab) { _owner = owner; _tab = tab; }

    public ObservableCollection<StreamEntryViewModel> Entries { get; } = [];
    public ObservableCollection<SavedMessage> SavedMessages { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEvents), nameof(IsWebSocket), nameof(IsActive))] public partial StreamMode Mode { get; set; }
    /// <summary>Events are arriving, or the WebSocket is connected.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend))] public partial bool IsLive { get; set; }
    [ObservableProperty] public partial string Filter { get; set; } = "";
    [ObservableProperty] public partial string StateText { get; set; } = "";
    [ObservableProperty] public partial string CountText { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsJson { get; set; }
    [ObservableProperty] public partial SavedMessage? SelectedSaved { get; set; }

    public bool IsEvents => Mode == StreamMode.Events;
    public bool IsWebSocket => Mode == StreamMode.WebSocket;
    public bool IsActive => Mode != StreamMode.None;
    public bool CanSend => IsLive && IsWebSocket;
    public bool HasSavedMessages => SavedMessages.Count > 0;

    // ------------------------------------------------------------------ server-sent events

    /// <summary>
    /// Reads a <c>text/event-stream</c> body handed over by the sender, on its thread, until it ends or Stop cancels it.
    /// The start is posted to the UI through <paramref name="started"/>; the events go through the queue.
    /// </summary>
    internal async Task ReadEventsAsync(IProgress<ApiResponse> started, ApiResponse head, Stream stream, CancellationToken cancellationToken)
    {
        started.Report(head);
        var parser = _parser = new SseParser();
        try
        {
            await foreach (var item in SseReader.ReadAsync(stream, parser, cancellationToken).ConfigureAwait(false)) _pending.Enqueue(StreamEntryViewModel.From(item));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (IOException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>On the UI thread, when the response's headers said it is an event stream.</summary>
    internal void EventsStarted()
    {
        Reset(StreamMode.Events);
        IsLive = true;
        StateText = "Receiving events…";
        StartFlushing();
    }

    /// <summary>On the UI thread, when the event stream ended or was stopped.</summary>
    internal void EventsEnded(bool stopped)
    {
        if (Mode != StreamMode.Events) return;
        StopFlushing();
        IsLive = false;
        var retry = _parser?.Retry is { } wait ? $" The server asked clients to reconnect after {wait.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture)} s." : "";
        StateText = (stopped ? "Stopped." : "The server ended the stream.") + retry;
    }

    // ------------------------------------------------------------------ WebSocket

    /// <summary>Connects the tab's WebSocket request, closing a connection it already has.</summary>
    internal async Task ConnectAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        await EndConnectionAsync(quiet: true);
        Reset(StreamMode.WebSocket);
        var generation = _generation;
        StateText = "Connecting…";
        StartFlushing();
        try
        {
            var session = await _owner.Sender.ConnectWebSocketAsync(request, collection, environment, message => { if (generation == _generation) _pending.Enqueue(StreamEntryViewModel.From(message)); }, cancellationToken);
            if (generation != _generation) { await session.DisposeAsync(); return; }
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
        StateText = "Disconnected";
        StopFlushing();
        await session.DisposeAsync();
    }

    [RelayCommand]
    private Task DisconnectAsync() => EndConnectionAsync(quiet: false);

    internal async Task EndConnectionAsync(bool quiet)
    {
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
        _generation++;
        StopFlushing();
        return EndConnectionAsync(quiet: true);
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (_session is not { } session) { _owner.Report("Connect first: the Send button connects a ws:// or wss:// address."); return; }
        var text = _owner.ResolveVariables(_tab, Message);
        if (MessageIsJson)
        {
            try { using var _ = JsonDocument.Parse(text); }
            catch (JsonException exception) { _owner.Report("The message is not valid JSON: " + exception.Message); return; }
        }
        try { await session.SendTextAsync(text, _owner.Lifetime); }
        catch (ApiRequestException exception) { _owner.Report(exception.Message); }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    private void FormatMessage()
    {
        var indented = StreamEntryViewModel.Indent(Message);
        if (ReferenceEquals(indented, Message)) { _owner.Report("The message is not a JSON object or array."); return; }
        Message = indented;
        MessageIsJson = true;
    }

    /// <summary>Keeps the message with the request, to send again; it is saved with the request.</summary>
    [RelayCommand]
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
        _tab.MessagesEdited();
    }

    [RelayCommand]
    private void DeleteSavedMessage()
    {
        if (SelectedSaved is not { } saved) return;
        SavedMessages.Remove(saved);
        SelectedSaved = null;
        OnPropertyChanged(nameof(HasSavedMessages));
        _tab.MessagesEdited();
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
        foreach (var message in messages ?? []) SavedMessages.Add(ApiJson.Clone(message));
        OnPropertyChanged(nameof(HasSavedMessages));
    }

    internal List<SavedMessage>? MessagesModel() => SavedMessages.Count == 0 ? null : SavedMessages.Select(ApiJson.Clone).ToList();

    // ------------------------------------------------------------------ the list

    [RelayCommand]
    private void Stop()
    {
        if (IsWebSocket) DisconnectCommand.Execute(null);
        else _tab.SendCancelCommand.Execute(null);
    }

    [RelayCommand]
    private void Clear()
    {
        while (_pending.TryDequeue(out _)) { }
        _log.Clear();
        Entries.Clear();
        UpdateCount();
    }

    partial void OnFilterChanged(string value) => Refilter();

    private void Reset(StreamMode mode)
    {
        _generation++;
        Clear();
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

    // Runs on the UI thread: it is started there, and Task.Delay resumes where it was awaited.
    private async Task FlushLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try { await Task.Delay(FlushInterval, cancellationToken); }
            catch (OperationCanceledException) { return; }
            Flush();
        }
    }

    private void Flush()
    {
        if (_pending.IsEmpty) return;
        var batch = new List<StreamEntryViewModel>();
        while (_pending.TryDequeue(out var entry)) batch.Add(entry);
        var filter = Filter.Trim();
        // A burst larger than the list holds is laid out once, from the log, instead of entry by entry.
        var rebuild = batch.Count > 200;
        foreach (var entry in batch)
        {
            if (_log.Add(entry, out var removed) && !rebuild && removed is not null && Entries.Count > 0 && ReferenceEquals(Entries[0], removed)) Entries.RemoveAt(0);
            if (!rebuild && Matches(entry, filter)) Entries.Add(entry);
        }
        if (rebuild) Refilter();
        UpdateCount();
    }

    private void Refilter()
    {
        var filter = Filter.Trim();
        Entries.Clear();
        foreach (var entry in _log.Items()) if (Matches(entry, filter)) Entries.Add(entry);
        UpdateCount();
    }

    private static bool Matches(StreamEntryViewModel entry, string filter) => StreamFilter.Matches(filter, entry.Kind, entry.Id, entry.Data);

    private void UpdateCount()
    {
        var noun = IsWebSocket ? "message" : "event";
        var total = _log.Total;
        var text = total == 1 ? "1 " + noun : total.ToString("N0", CultureInfo.CurrentCulture) + " " + noun + "s";
        if (Filter.Trim().Length > 0) text = Entries.Count.ToString("N0", CultureInfo.CurrentCulture) + " shown of " + text;
        if (_log.Dropped > 0) text += $" · the oldest {_log.Dropped.ToString("N0", CultureInfo.CurrentCulture)} let go";
        CountText = total == 0 ? "" : text;
    }
}
