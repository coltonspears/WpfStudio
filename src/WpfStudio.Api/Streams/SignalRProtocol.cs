using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WpfStudio.Api.Streams;

/// <summary>The message types of the SignalR hub protocol.</summary>
public enum SignalRMessageType
{
    Invocation = 1, StreamItem = 2, Completion = 3, StreamInvocation = 4, CancelInvocation = 5, Ping = 6, Close = 7,
}

/// <summary>How the Invoke button calls a hub method.</summary>
public enum SignalRInvokeMode { WaitForResult, SendWithoutWaiting, Stream }

/// <summary>
/// One hub protocol message, read from JSON. Only the fields its type uses are set; JSON values are kept as copies, so
/// the message outlives the bytes it was read from.
/// </summary>
public sealed record SignalRMessage(SignalRMessageType Type)
{
    public string? InvocationId { get; init; }
    public string? Target { get; init; }
    /// <summary>The arguments of an invocation, as a JSON array.</summary>
    public JsonElement? Arguments { get; init; }
    /// <summary>A stream item, or a completion's result.</summary>
    public JsonElement? Item { get; init; }
    public bool HasResult { get; init; }
    /// <summary>A completion's or close's error.</summary>
    public string? Error { get; init; }
    public bool AllowReconnect { get; init; }
}

/// <summary>Reads and writes the JSON hub protocol's messages, without their record separators.</summary>
public static class SignalRProtocol
{
    public const string ProtocolName = "json";
    public const int ProtocolVersion = 1;
    private static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The handshake the client opens with, separator included.</summary>
    public static byte[] Handshake() => Frame(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("protocol", ProtocolName);
        writer.WriteNumber("version", ProtocolVersion);
        writer.WriteEndObject();
    });

    /// <summary>The server's reply to the handshake: null when it accepted, or the reason it gave for refusing.</summary>
    public static string? ReadHandshakeReply(ReadOnlyMemory<byte> message)
    {
        try
        {
            using var document = JsonDocument.Parse(message);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return "The hub's reply to the handshake is not a JSON object.";
            return document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        }
        catch (JsonException exception)
        {
            return "The hub's reply to the handshake is not JSON: " + exception.Message;
        }
    }

    /// <summary>Reads one message. Throws <see cref="JsonException"/> when it is not JSON or not a hub message.</summary>
    public static SignalRMessage Parse(ReadOnlyMemory<byte> message)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("A hub message is a JSON object.");
        if (!root.TryGetProperty("type", out var typeValue) || typeValue.ValueKind != JsonValueKind.Number || !typeValue.TryGetInt32(out var type))
            throw new JsonException("The message has no type.");
        if (type is < 1 or > 7) throw new JsonException($"The message type {type} is not one this client knows.");
        return new SignalRMessage((SignalRMessageType)type)
        {
            InvocationId = Text(root, "invocationId"),
            Target = Text(root, "target"),
            Arguments = root.TryGetProperty("arguments", out var arguments) && arguments.ValueKind == JsonValueKind.Array ? arguments.Clone() : null,
            Item = root.TryGetProperty(type == 3 ? "result" : "item", out var item) ? item.Clone() : null,
            HasResult = type == 3 && root.TryGetProperty("result", out _),
            Error = Text(root, "error"),
            AllowReconnect = root.TryGetProperty("allowReconnect", out var reconnect) && reconnect.ValueKind == JsonValueKind.True,
        };
    }

    /// <summary>
    /// Checks that hub arguments are a JSON array and returns them as one, or the reason they are not.
    /// Empty text is no arguments.
    /// </summary>
    public static bool TryReadArguments(string text, out JsonElement arguments, out string error)
    {
        error = "";
        arguments = default;
        if (string.IsNullOrWhiteSpace(text)) text = "[]";
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                error = "Arguments are a JSON array, such as [\"hello\", 3].";
                return false;
            }
            arguments = document.RootElement.Clone();
            return true;
        }
        catch (JsonException exception)
        {
            error = "Not valid JSON: " + exception.Message;
            return false;
        }
    }

    /// <summary>Calls a hub method; without an invocation id the hub sends no completion.</summary>
    public static byte[] Invocation(string? invocationId, string target, JsonElement arguments, bool stream = false) => Frame(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("type", (int)(stream ? SignalRMessageType.StreamInvocation : SignalRMessageType.Invocation));
        if (invocationId is not null) writer.WriteString("invocationId", invocationId);
        writer.WriteString("target", target);
        writer.WritePropertyName("arguments");
        arguments.WriteTo(writer);
        writer.WriteEndObject();
    });

    public static byte[] CancelInvocation(string invocationId) => Frame(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("type", (int)SignalRMessageType.CancelInvocation);
        writer.WriteString("invocationId", invocationId);
        writer.WriteEndObject();
    });

    /// <summary>The answer to a server's invocation that waits for a result, when the client has no handler for it.</summary>
    public static byte[] CompletionError(string invocationId, string error) => Frame(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("type", (int)SignalRMessageType.Completion);
        writer.WriteString("invocationId", invocationId);
        writer.WriteString("error", error);
        writer.WriteEndObject();
    });

    public static byte[] Ping() => Frame(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("type", (int)SignalRMessageType.Ping);
        writer.WriteEndObject();
    });

    /// <summary>The bytes as UTF-8 text without the record separator: what the log shows of a message sent.</summary>
    public static string TextOf(ReadOnlySpan<byte> framed) =>
        Encoding.UTF8.GetString(framed.Length > 0 && framed[^1] == SignalRFramer.RecordSeparator ? framed[..^1] : framed);

    /// <summary>A JSON value indented, for the log.</summary>
    public static string Format(JsonElement? value) => value is { } element ? JsonSerializer.Serialize(element, Indented) : "";

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static byte[] Frame(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer, Compact)) write(writer);
        var bytes = new byte[buffer.WrittenCount + 1];
        buffer.WrittenSpan.CopyTo(bytes);
        bytes[^1] = SignalRFramer.RecordSeparator;
        return bytes;
    }
}
