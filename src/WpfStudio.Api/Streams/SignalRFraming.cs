namespace WpfStudio.Api.Streams;

/// <summary>
/// Cuts the bytes a SignalR hub sends into its messages. The JSON hub protocol ends every message with the record
/// separator (0x1E), and a WebSocket frame may hold part of a message, several messages, or nothing at all, so bytes are
/// kept until their separator arrives. Bytes, not text: a frame can end inside a character.
/// </summary>
public sealed class SignalRFramer
{
    public const byte RecordSeparator = 0x1E;
    /// <summary>The longest message kept by default; a longer one is let go and counted, and the next one is read as usual.</summary>
    public const int DefaultMaxMessageBytes = 16 * 1024 * 1024;
    private readonly int _maxMessageBytes;
    private byte[] _buffer = new byte[4096];
    private int _length;
    // Past the limit: the rest of the message, up to its separator, is skipped.
    private bool _skipping;

    public SignalRFramer(int maxMessageBytes = DefaultMaxMessageBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMessageBytes, 1);
        _maxMessageBytes = maxMessageBytes;
    }

    /// <summary>Messages longer than the limit that were let go.</summary>
    public int Dropped { get; private set; }
    /// <summary>Bytes of a message whose separator has not arrived yet.</summary>
    public int Pending => _length;

    /// <summary>Takes the next bytes received and returns the messages they complete, oldest first, without their separators. Empty messages are skipped.</summary>
    public List<byte[]> Push(ReadOnlySpan<byte> chunk)
    {
        var messages = new List<byte[]>();
        while (chunk.Length > 0)
        {
            var end = chunk.IndexOf(RecordSeparator);
            var part = end < 0 ? chunk : chunk[..end];
            if (!_skipping)
            {
                if (_length + part.Length > _maxMessageBytes)
                {
                    _skipping = true;
                    _length = 0;
                    Dropped++;
                }
                else Append(part);
            }
            if (end < 0) break;
            if (!_skipping && _length > 0) messages.Add(_buffer.AsSpan(0, _length).ToArray());
            _length = 0;
            _skipping = false;
            chunk = chunk[(end + 1)..];
        }
        // A long message leaves a large buffer behind: it is given back once nothing is pending.
        if (_length == 0 && _buffer.Length > 1024 * 1024) _buffer = new byte[4096];
        return messages;
    }

    private void Append(ReadOnlySpan<byte> part)
    {
        if (_length + part.Length > _buffer.Length) Array.Resize(ref _buffer, Math.Max(_length + part.Length, Math.Min(_buffer.Length * 2, _maxMessageBytes)));
        part.CopyTo(_buffer.AsSpan(_length));
        _length += part.Length;
    }
}
