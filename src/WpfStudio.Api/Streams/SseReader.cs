using System.Runtime.CompilerServices;
using System.Text;

namespace WpfStudio.Api.Streams;

/// <summary>One server-sent event: its type, id and data, and when it arrived.</summary>
/// <param name="Event">The event's type; "message" when the server named none.</param>
/// <param name="Id">The last event id the stream set, which a reconnecting client sends back.</param>
public sealed record SseEvent(string Event, string Id, string Data, DateTimeOffset ReceivedAt);

/// <summary>
/// Reads a <c>text/event-stream</c> as the HTML standard describes: lines end in CR, LF or CRLF, a blank line ends an
/// event, <c>data</c> lines are joined with line feeds, lines starting with a colon are comments, and <c>retry</c> sets
/// the reconnection time. Text arrives in pieces cut anywhere, a line ending included, and is fed as it comes.
/// </summary>
public sealed class SseParser(TimeProvider? time = null)
{
    /// <summary>The longest line kept; a longer one is cut there, so a server that never ends a line cannot use up memory.</summary>
    public const int MaxLineLength = 1024 * 1024;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly StringBuilder _line = new();
    private readonly StringBuilder _data = new();
    private string _event = "";
    private bool _hasData;
    private bool _afterCarriageReturn;
    private bool _started;

    /// <summary>The id of the last event, sent back by a client that reconnects.</summary>
    public string LastEventId { get; private set; } = "";
    /// <summary>The reconnection time the server asked for, or null when it did not.</summary>
    public TimeSpan? Retry { get; private set; }
    /// <summary>Comment lines seen, such as the keep-alives some servers send.</summary>
    public int Comments { get; private set; }

    /// <summary>Reads a piece of the stream and returns the events it completed.</summary>
    public IReadOnlyList<SseEvent> Feed(ReadOnlySpan<char> text)
    {
        List<SseEvent>? events = null;
        foreach (var c in text)
        {
            if (!_started)
            {
                _started = true;
                if (c == '\uFEFF') continue;
            }
            if (_afterCarriageReturn)
            {
                _afterCarriageReturn = false;
                if (c == '\n') continue;
            }
            if (c is '\r' or '\n')
            {
                _afterCarriageReturn = c == '\r';
                if (EndLine() is { } completed) (events ??= []).Add(completed);
            }
            else if (_line.Length < MaxLineLength) _line.Append(c);
        }
        return events ?? (IReadOnlyList<SseEvent>)[];
    }

    /// <summary>The stream ended: an event without its blank line is dropped, as the standard says.</summary>
    public void Complete()
    {
        _line.Clear();
        ResetEvent();
    }

    private SseEvent? EndLine()
    {
        var line = _line.ToString();
        _line.Clear();
        if (line.Length == 0) return Dispatch();
        if (line[0] == ':')
        {
            Comments++;
            return null;
        }
        var colon = line.IndexOf(':', StringComparison.Ordinal);
        var field = colon < 0 ? line : line[..colon];
        var value = colon < 0 ? "" : line[(colon + 1)..];
        if (value.StartsWith(' ')) value = value[1..];
        switch (field)
        {
            case "event":
                _event = value;
                break;
            case "data":
                if (_hasData) _data.Append('\n');
                _data.Append(value);
                _hasData = true;
                break;
            case "id" when !value.Contains('\0', StringComparison.Ordinal):
                LastEventId = value;
                break;
            case "retry" when value.Length > 0 && value.All(char.IsAsciiDigit) && long.TryParse(value, out var milliseconds):
                Retry = TimeSpan.FromMilliseconds(milliseconds);
                break;
        }
        return null;
    }

    private SseEvent? Dispatch()
    {
        if (!_hasData)
        {
            _event = "";
            return null;
        }
        var dispatched = new SseEvent(_event.Length == 0 ? "message" : _event, LastEventId, _data.ToString(), _time.GetLocalNow());
        ResetEvent();
        return dispatched;
    }

    private void ResetEvent()
    {
        _data.Clear();
        _hasData = false;
        _event = "";
    }
}

/// <summary>Reads server-sent events from a response body as they arrive.</summary>
public static class SseReader
{
    public const string MediaType = "text/event-stream";

    public static bool IsEventStream(string? mediaType) => string.Equals(mediaType?.Trim(), MediaType, StringComparison.OrdinalIgnoreCase);

    /// <summary>Each event as soon as its blank line arrives, until the stream ends or is cancelled.</summary>
    public static async IAsyncEnumerable<SseEvent> ReadAsync(Stream stream, SseParser? parser = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        parser ??= new SseParser();
        // A decoder keeps the bytes of a character cut between two reads until the rest arrives.
        var decoder = new UTF8Encoding(false).GetDecoder();
        var bytes = new byte[16 * 1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        while (true)
        {
            var read = await stream.ReadAsync(bytes, cancellationToken).ConfigureAwait(false);
            var count = decoder.GetChars(bytes, 0, read, chars, 0, flush: read == 0);
            foreach (var item in parser.Feed(chars.AsSpan(0, count))) yield return item;
            if (read == 0) break;
        }
        parser.Complete();
    }
}
