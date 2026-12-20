using System.Buffers;
using System.Text;
using System.Text.Json;

namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// Reads JSON one token at a time from a stream. Only the token being read is held in memory, so a restore file of tens of
/// megabytes costs a small buffer rather than a document model of the whole file. Values nobody asks for are skipped
/// without being decoded.
/// </summary>
internal sealed class DependencyJsonStream : IDisposable
{
    /// <summary>The longest single token accepted; a string longer than this is no restore file.</summary>
    private const int MaximumToken = 64 * 1024 * 1024;
    private readonly Stream _stream;
    private readonly CancellationToken _cancellationToken;
    private byte[] _buffer;
    private int _start, _end, _tokens;
    private bool _final, _started;
    private JsonReaderState _state = new(new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

    public DependencyJsonStream(Stream stream, CancellationToken cancellationToken, int bufferSize = 64 * 1024)
    {
        _stream = stream;
        _cancellationToken = cancellationToken;
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(bufferSize, 16));
    }

    public JsonTokenType TokenType { get; private set; }
    /// <summary>The depth of the current token; a container's start and end tokens share it.</summary>
    public int Depth { get; private set; }
    /// <summary>The current property name or string, or the text of a number; null for other tokens and for values read without decoding.</summary>
    public string? Text { get; private set; }

    /// <summary>Moves to the next token; false at the end of the data.</summary>
    public bool Read(bool decode = true)
    {
        if ((++_tokens & 0xFFF) == 0) _cancellationToken.ThrowIfCancellationRequested();
        while (true)
        {
            var reader = new Utf8JsonReader(_buffer.AsSpan(_start, _end - _start), _final, _state);
            bool read = reader.Read();
            if (read)
            {
                TokenType = reader.TokenType;
                Depth = reader.CurrentDepth;
                Text = !decode ? null : reader.TokenType switch
                {
                    JsonTokenType.PropertyName or JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Number => Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan),
                    _ => null,
                };
            }
            // A token cut off by the end of the buffer is not consumed; the reader says how far it got either way.
            _start += (int)reader.BytesConsumed;
            _state = reader.CurrentState;
            if (read) return true;
            if (_final) return false;
            Fill();
        }
    }

    /// <summary>Leaves the stream on the last token of the current value: the end of a container, or the value itself.</summary>
    public void Skip()
    {
        if (TokenType == JsonTokenType.PropertyName) Read(decode: false);
        if (TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) return;
        int depth = Depth;
        while (Read(decode: false))
            if (TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray && Depth == depth) return;
        throw new InvalidDataException("The file ends in the middle of a value.");
    }

    /// <summary>Calls <paramref name="property"/> for each property of the object the stream is on, positioned on the property's value.
    /// The callback leaves the stream on the value's last token, by reading it or by calling <see cref="Skip"/>.
    /// Anything other than an object is skipped.</summary>
    public void Properties(Action<string> property)
    {
        if (TokenType != JsonTokenType.StartObject)
        {
            Skip();
            return;
        }
        int depth = Depth;
        while (Read())
        {
            if (TokenType == JsonTokenType.EndObject && Depth == depth) return;
            if (TokenType != JsonTokenType.PropertyName)
            {
                Skip();
                continue;
            }
            var name = Text ?? "";
            if (!Read(decode: true)) break;
            property(name);
        }
        throw new InvalidDataException("The file ends in the middle of an object.");
    }

    /// <summary>The property names of the object the stream is on, their values skipped.</summary>
    public List<string> Names()
    {
        var names = new List<string>();
        Properties(name =>
        {
            names.Add(name);
            Skip();
        });
        return names;
    }

    /// <summary>The strings of the array the stream is on; other items are skipped. Anything other than an array gives none.</summary>
    public List<string> Strings()
    {
        var items = new List<string>();
        Elements(() =>
        {
            if (TokenType == JsonTokenType.String && Text is { } text) items.Add(text); else Skip();
        });
        return items;
    }

    /// <summary>Calls <paramref name="element"/> for each item of the array the stream is on, positioned on the item.</summary>
    public void Elements(Action element)
    {
        if (TokenType != JsonTokenType.StartArray)
        {
            Skip();
            return;
        }
        int depth = Depth;
        while (Read())
        {
            if (TokenType == JsonTokenType.EndArray && Depth == depth) return;
            element();
        }
        throw new InvalidDataException("The file ends in the middle of an array.");
    }

    /// <summary>The current string value, or null after skipping anything else.</summary>
    public string? String()
    {
        if (TokenType == JsonTokenType.String) return Text;
        Skip();
        return null;
    }

    private void Fill()
    {
        int remaining = _end - _start;
        if (_start > 0)
        {
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, remaining);
            _start = 0;
            _end = remaining;
        }
        if (_end == _buffer.Length)
        {
            // One token fills the whole buffer: make room for it rather than fail, up to a size no restore file reaches.
            if (_buffer.Length >= MaximumToken) throw new InvalidDataException("A single value in the file is too large to be a restore file.");
            var larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
            Buffer.BlockCopy(_buffer, 0, larger, 0, _end);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }
        _cancellationToken.ThrowIfCancellationRequested();
        int read = _stream.Read(_buffer, _end, _buffer.Length - _end);
        if (read == 0)
        {
            _final = true;
            return;
        }
        _end += read;
        // A byte order mark is not JSON; a file written with one starts after it.
        if (!_started && _end >= 3 && _buffer[0] == 0xEF && _buffer[1] == 0xBB && _buffer[2] == 0xBF) _start = 3;
        if (_end >= 3) _started = true;
    }

    public void Dispose()
    {
        var buffer = _buffer;
        _buffer = [];
        if (buffer.Length > 0) ArrayPool<byte>.Shared.Return(buffer);
    }
}
