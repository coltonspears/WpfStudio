using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WpfStudio.Api.Grpc;

/// <summary>A JSON value that does not fit its field, or bytes that are not the message they should be.</summary>
public sealed class GrpcCodecException : Exception
{
    public GrpcCodecException() { }
    public GrpcCodecException(string message) : base(message) { }
    public GrpcCodecException(string message, Exception inner) : base(message, inner) { }
    public GrpcCodecException(string message, string path) : base(message) => Path = path;
    /// <summary>Where in the message, such as <c>order.lines[2].quantity</c>; empty for the message as a whole.</summary>
    public string Path { get; } = "";
}

/// <summary>A message read from the wire: its JSON, and how many fields it had that the descriptors do not know.</summary>
public sealed record GrpcDecodedMessage(JsonNode? Json, int UnknownFields)
{
    public string Text => GrpcCodec.Format(Json);
}

/// <summary>
/// Turns JSON into protobuf's binary encoding and back, driven by the descriptors and following the proto3 JSON
/// mapping: lowerCamelCase names written and both spellings read, enums by name, 64-bit integers as strings, bytes as
/// base64, and the well-known types in their JSON forms. Stateless; safe to call from any thread.
/// </summary>
public static partial class GrpcCodec
{
    internal const int MaxDepth = 100;
    private const string TypeUrlPrefix = "type.googleapis.com/";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = MaxDepth };
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    private const long MinTimestampSeconds = -62_135_596_800, MaxTimestampSeconds = 253_402_300_799, MaxDurationSeconds = 315_576_000_000;

    public static string Format(JsonNode? json) => json is null ? "null" : json.ToJsonString(Indented);

    // ================================================================== JSON to binary

    /// <summary>Encodes a JSON message. Empty text is the empty message.</summary>
    /// <param name="types">Looks up the type named in an <c>Any</c>'s <c>@type</c>; without it an Any needs its bytes as base64.</param>
    /// <exception cref="GrpcCodecException">The JSON is not valid, or a value does not fit its field; the message names the field's path.</exception>
    public static byte[] Encode(GrpcMessageType type, string json, GrpcProtoSet? types = null)
    {
        if (json.Trim().Length == 0) return [];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Lenient);
        }
        catch (JsonException exception)
        {
            throw new GrpcCodecException("The message is not valid JSON: " + exception.Message, "");
        }
        using (document)
        {
            var writer = new GrpcWireWriter();
            new Encoder(types).Message(type, document.RootElement, "", writer, 0);
            return writer.ToArray();
        }
    }

    private sealed class Encoder(GrpcProtoSet? types)
    {
        public void Message(GrpcMessageType type, JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            if (depth > MaxDepth) throw Error(path, "nests deeper than " + MaxDepth + " levels");
            if (WellKnown(type, element, path, writer, depth)) return;
            if (element.ValueKind != JsonValueKind.Object) throw Error(path, $"should be an object ({type.Name}), not {Describe(element)}");
            var chosen = new List<(GrpcField Field, JsonElement Value, string Path)>();
            var seen = new Dictionary<GrpcField, string>();
            var oneofs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                var fieldPath = Join(path, property.Name);
                var field = type.FieldByName(property.Name) ?? throw Error(fieldPath, $"is not a field of {type.Name}. Its fields are: {FieldList(type)}");
                if (seen.TryGetValue(field, out var earlier)) throw Error(fieldPath, $"sets the same field as {earlier}");
                seen[field] = property.Name;
                if (property.Value.ValueKind == JsonValueKind.Null && field.MessageType?.FullName != "google.protobuf.Value") continue;
                if (field.Oneof is { } oneof)
                {
                    if (oneofs.TryGetValue(oneof, out var other)) throw Error(path, $"sets both {other} and {property.Name}, which belong to the oneof {oneof}: set only one of them");
                    oneofs[oneof] = property.Name;
                }
                chosen.Add((field, property.Value, fieldPath));
            }
            foreach (var field in type.Fields.Where(field => field.IsRequired && !seen.ContainsKey(field)))
                throw Error(Join(path, field.JsonName), $"is required by {type.Name} but is missing");
            foreach (var (field, value, fieldPath) in chosen.OrderBy(entry => entry.Field.Number)) Field(field, value, fieldPath, writer, depth);
        }

        private void Field(GrpcField field, JsonElement value, string path, GrpcWireWriter writer, int depth)
        {
            if (field.IsMap)
            {
                Map(field, value, path, writer, depth);
                return;
            }
            if (!field.IsRepeated)
            {
                Single(field, value, path, writer, depth);
                return;
            }
            if (value.ValueKind != JsonValueKind.Array) throw Error(path, $"should be an array, not {Describe(value)}");
            if (field.IsPacked)
            {
                var packed = new GrpcWireWriter();
                var index = 0;
                foreach (var item in value.EnumerateArray())
                {
                    var itemPath = path + "[" + index++ + "]";
                    if (item.ValueKind == JsonValueKind.Null) throw Error(itemPath, "cannot be null");
                    Scalar(field, item, itemPath, packed);
                }
                if (packed.Length == 0) return;
                writer.Tag(field.Number, GrpcWireType.LengthDelimited);
                writer.Bytes(packed.Written);
                return;
            }
            var i = 0;
            foreach (var item in value.EnumerateArray())
            {
                var itemPath = path + "[" + i++ + "]";
                if (item.ValueKind == JsonValueKind.Null && field.MessageType?.FullName != "google.protobuf.Value") throw Error(itemPath, "cannot be null");
                Single(field, item, itemPath, writer, depth);
            }
        }

        private void Map(GrpcField field, JsonElement value, string path, GrpcWireWriter writer, int depth)
        {
            if (value.ValueKind != JsonValueKind.Object) throw Error(path, $"is a map and should be an object, not {Describe(value)}");
            var entryType = field.MessageType!;
            var keyField = entryType.FieldByNumber(1)!;
            var valueField = entryType.FieldByNumber(2)!;
            foreach (var property in value.EnumerateObject())
            {
                var entryPath = path + "[" + JsonSerializer.Serialize(property.Name) + "]";
                var entry = new GrpcWireWriter();
                entry.Tag(1, WireTypeOf(keyField.Type));
                MapKey(keyField, property.Name, entryPath, entry);
                if (property.Value.ValueKind == JsonValueKind.Null && valueField.MessageType?.FullName != "google.protobuf.Value") throw Error(entryPath, "cannot be null");
                Single(valueField, property.Value, entryPath, entry, depth + 1, always: true);
                writer.Tag(field.Number, GrpcWireType.LengthDelimited);
                writer.Bytes(entry.Written);
            }
        }

        private static void MapKey(GrpcField key, string text, string path, GrpcWireWriter writer)
        {
            switch (key.Type)
            {
                case GrpcFieldType.String:
                    writer.Bytes(Encoding.UTF8.GetBytes(text));
                    return;
                case GrpcFieldType.Bool:
                    writer.Varint(text switch { "true" => 1UL, "false" => 0UL, _ => throw Error(path, "is a map key that should be \"true\" or \"false\"") });
                    return;
                default:
                    using (var document = JsonDocument.Parse(JsonSerializer.Serialize(text))) WriteScalarValue(key, document.RootElement, path, writer);
                    return;
            }
        }

        /// <param name="always">Write the value even when it is the default, as a map entry's value is.</param>
        private void Single(GrpcField field, JsonElement value, string path, GrpcWireWriter writer, int depth, bool always = false)
        {
            if (field.IsMessage)
            {
                var inner = new GrpcWireWriter();
                Message(field.MessageType!, value, path, inner, depth + 1);
                if (field.Type == GrpcFieldType.Group)
                {
                    writer.Tag(field.Number, GrpcWireType.StartGroup);
                    writer.Raw(inner.Written);
                    writer.Tag(field.Number, GrpcWireType.EndGroup);
                    return;
                }
                writer.Tag(field.Number, GrpcWireType.LengthDelimited);
                writer.Bytes(inner.Written);
                return;
            }
            // Implicit presence: a default value is not written, as the reference implementation does.
            var scratch = new GrpcWireWriter();
            var isDefault = WriteScalarValue(field, value, path, scratch);
            if (isDefault && !always && !field.HasPresence && !field.IsRepeated) return;
            writer.Tag(field.Number, WireTypeOf(field.Type));
            writer.Raw(scratch.Written);
        }

        private static void Scalar(GrpcField field, JsonElement value, string path, GrpcWireWriter writer) => WriteScalarValue(field, value, path, writer);

        // ---------------------------------------------------------------- well-known types

        private bool WellKnown(GrpcMessageType type, JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            switch (type.FullName)
            {
                case "google.protobuf.Timestamp":
                    {
                        var (seconds, nanos) = ParseTimestamp(element, path);
                        WriteSecondsNanos(seconds, nanos, writer);
                        return true;
                    }
                case "google.protobuf.Duration":
                    {
                        var (seconds, nanos) = ParseDuration(element, path);
                        WriteSecondsNanos(seconds, nanos, writer);
                        return true;
                    }
                case "google.protobuf.DoubleValue" or "google.protobuf.FloatValue" or "google.protobuf.Int64Value" or "google.protobuf.UInt64Value" or "google.protobuf.Int32Value"
                    or "google.protobuf.UInt32Value" or "google.protobuf.BoolValue" or "google.protobuf.StringValue" or "google.protobuf.BytesValue":
                    {
                        var field = type.FieldByNumber(1) ?? throw Error(path, $"{type.FullName} has no value field");
                        var scratch = new GrpcWireWriter();
                        if (!WriteScalarValue(field, element, path, scratch))
                        {
                            writer.Tag(1, WireTypeOf(field.Type));
                            writer.Raw(scratch.Written);
                        }
                        return true;
                    }
                case "google.protobuf.Empty":
                    if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Any()) throw Error(path, "is google.protobuf.Empty and should be {}");
                    return true;
                case "google.protobuf.FieldMask":
                    {
                        if (element.ValueKind != JsonValueKind.String) throw Error(path, "is a field mask and should be a string of comma-separated paths, such as \"name,address.city\"");
                        foreach (var item in element.GetString()!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            writer.Tag(1, GrpcWireType.LengthDelimited);
                            writer.Bytes(Encoding.UTF8.GetBytes(SnakeCase(item)));
                        }
                        return true;
                    }
                case "google.protobuf.Struct":
                    if (element.ValueKind != JsonValueKind.Object) throw Error(path, $"is a Struct and should be an object, not {Describe(element)}");
                    WriteStruct(element, path, writer, depth);
                    return true;
                case "google.protobuf.Value":
                    WriteValue(element, path, writer, depth);
                    return true;
                case "google.protobuf.ListValue":
                    if (element.ValueKind != JsonValueKind.Array) throw Error(path, $"is a ListValue and should be an array, not {Describe(element)}");
                    WriteList(element, path, writer, depth);
                    return true;
                case "google.protobuf.Any":
                    WriteAny(element, path, writer, depth);
                    return true;
                default:
                    return false;
            }
        }

        private static void WriteSecondsNanos(long seconds, int nanos, GrpcWireWriter writer)
        {
            if (seconds != 0)
            {
                writer.Tag(1, GrpcWireType.Varint);
                writer.Varint((ulong)seconds);
            }
            if (nanos != 0)
            {
                writer.Tag(2, GrpcWireType.Varint);
                writer.Varint((ulong)(long)nanos);
            }
        }

        private void WriteStruct(JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            foreach (var property in element.EnumerateObject())
            {
                var entry = new GrpcWireWriter();
                entry.Tag(1, GrpcWireType.LengthDelimited);
                entry.Bytes(Encoding.UTF8.GetBytes(property.Name));
                var value = new GrpcWireWriter();
                WriteValue(property.Value, Join(path, property.Name), value, depth + 1);
                entry.Tag(2, GrpcWireType.LengthDelimited);
                entry.Bytes(value.Written);
                writer.Tag(1, GrpcWireType.LengthDelimited);
                writer.Bytes(entry.Written);
            }
        }

        private void WriteList(JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                var value = new GrpcWireWriter();
                WriteValue(item, path + "[" + index++ + "]", value, depth + 1);
                writer.Tag(1, GrpcWireType.LengthDelimited);
                writer.Bytes(value.Written);
            }
        }

        private void WriteValue(JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            if (depth > MaxDepth) throw Error(path, "nests deeper than " + MaxDepth + " levels");
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                    writer.Tag(1, GrpcWireType.Varint);
                    writer.Varint(0);
                    break;
                case JsonValueKind.Number:
                    writer.Tag(2, GrpcWireType.Fixed64);
                    writer.Fixed64(BitConverter.DoubleToUInt64Bits(element.GetDouble()));
                    break;
                case JsonValueKind.String:
                    writer.Tag(3, GrpcWireType.LengthDelimited);
                    writer.Bytes(Encoding.UTF8.GetBytes(element.GetString()!));
                    break;
                case JsonValueKind.True or JsonValueKind.False:
                    writer.Tag(4, GrpcWireType.Varint);
                    writer.Varint(element.GetBoolean() ? 1UL : 0UL);
                    break;
                case JsonValueKind.Object:
                    {
                        var inner = new GrpcWireWriter();
                        WriteStruct(element, path, inner, depth + 1);
                        writer.Tag(5, GrpcWireType.LengthDelimited);
                        writer.Bytes(inner.Written);
                        break;
                    }
                case JsonValueKind.Array:
                    {
                        var inner = new GrpcWireWriter();
                        WriteList(element, path, inner, depth + 1);
                        writer.Tag(6, GrpcWireType.LengthDelimited);
                        writer.Bytes(inner.Written);
                        break;
                    }
                default:
                    throw Error(path, "is not a JSON value");
            }
        }

        private void WriteAny(JsonElement element, string path, GrpcWireWriter writer, int depth)
        {
            if (element.ValueKind != JsonValueKind.Object) throw Error(path, $"is an Any and should be an object with \"@type\", not {Describe(element)}");
            if (!element.EnumerateObject().Any()) return;
            if (!element.TryGetProperty("@type", out var typeUrl) || typeUrl.ValueKind != JsonValueKind.String || typeUrl.GetString()!.Trim().Length == 0)
                throw Error(path, "is an Any and needs \"@type\", such as \"type.googleapis.com/package.Message\"");
            var url = typeUrl.GetString()!.Trim();
            var name = url[(url.LastIndexOf('/') + 1)..];
            byte[] bytes;
            if (types?.FindMessage(name) is { } packed)
            {
                var inner = new GrpcWireWriter();
                if (IsWellKnown(packed.FullName))
                {
                    if (!element.TryGetProperty("value", out var wrapped)) throw Error(path, $"is an Any holding {packed.FullName}, whose JSON goes in \"value\"");
                    Message(packed, wrapped, Join(path, "value"), inner, depth + 1);
                }
                else
                {
                    // The packed message's fields sit beside @type.
                    using var copy = JsonDocument.Parse(WithoutType(element));
                    Message(packed, copy.RootElement, path, inner, depth + 1);
                }
                bytes = inner.ToArray();
            }
            else if (element.TryGetProperty("value", out var raw) && raw.ValueKind == JsonValueKind.String)
            {
                bytes = Base64(raw.GetString()!, Join(path, "value"));
            }
            else throw Error(path, $"is an Any of type {name}, which the loaded descriptors do not describe. Load the .proto file that declares it, or give its bytes as base64 in \"value\"");
            writer.Tag(1, GrpcWireType.LengthDelimited);
            writer.Bytes(Encoding.UTF8.GetBytes(url));
            if (bytes.Length > 0)
            {
                writer.Tag(2, GrpcWireType.LengthDelimited);
                writer.Bytes(bytes);
            }
        }

        private static string WithoutType(JsonElement element)
        {
            var node = JsonNode.Parse(element.GetRawText())!.AsObject();
            node.Remove("@type");
            return node.ToJsonString();
        }
    }

    /// <summary>Writes a scalar's value (no tag). Returns whether it is the type's default, which implicit presence leaves out.</summary>
    private static bool WriteScalarValue(GrpcField field, JsonElement value, string path, GrpcWireWriter writer)
    {
        switch (field.Type)
        {
            case GrpcFieldType.Int32:
                {
                    var v = (int)Integer(value, path, int.MinValue, int.MaxValue, "a 32-bit whole number");
                    writer.Varint((ulong)(long)v);
                    return v == 0;
                }
            case GrpcFieldType.SInt32:
                {
                    var v = (int)Integer(value, path, int.MinValue, int.MaxValue, "a 32-bit whole number");
                    writer.Varint(GrpcWireWriter.ZigZag32(v));
                    return v == 0;
                }
            case GrpcFieldType.SFixed32:
                {
                    var v = (int)Integer(value, path, int.MinValue, int.MaxValue, "a 32-bit whole number");
                    writer.Fixed32((uint)v);
                    return v == 0;
                }
            case GrpcFieldType.UInt32:
                {
                    var v = (uint)Integer(value, path, 0, uint.MaxValue, "a whole number from 0 to 4294967295");
                    writer.Varint(v);
                    return v == 0;
                }
            case GrpcFieldType.Fixed32:
                {
                    var v = (uint)Integer(value, path, 0, uint.MaxValue, "a whole number from 0 to 4294967295");
                    writer.Fixed32(v);
                    return v == 0;
                }
            case GrpcFieldType.Int64:
                {
                    var v = (long)Integer(value, path, long.MinValue, long.MaxValue, "a 64-bit whole number");
                    writer.Varint((ulong)v);
                    return v == 0;
                }
            case GrpcFieldType.SInt64:
                {
                    var v = (long)Integer(value, path, long.MinValue, long.MaxValue, "a 64-bit whole number");
                    writer.Varint(GrpcWireWriter.ZigZag64(v));
                    return v == 0;
                }
            case GrpcFieldType.SFixed64:
                {
                    var v = (long)Integer(value, path, long.MinValue, long.MaxValue, "a 64-bit whole number");
                    writer.Fixed64((ulong)v);
                    return v == 0;
                }
            case GrpcFieldType.UInt64:
                {
                    var v = (ulong)Integer(value, path, 0, ulong.MaxValue, "a whole number of 0 or more");
                    writer.Varint(v);
                    return v == 0;
                }
            case GrpcFieldType.Fixed64:
                {
                    var v = (ulong)Integer(value, path, 0, ulong.MaxValue, "a whole number of 0 or more");
                    writer.Fixed64(v);
                    return v == 0;
                }
            case GrpcFieldType.Double:
                {
                    var v = Real(value, path, single: false);
                    writer.Fixed64(BitConverter.DoubleToUInt64Bits(v));
                    return BitConverter.DoubleToUInt64Bits(v) == 0;
                }
            case GrpcFieldType.Float:
                {
                    var v = (float)Real(value, path, single: true);
                    writer.Fixed32(BitConverter.SingleToUInt32Bits(v));
                    return BitConverter.SingleToUInt32Bits(v) == 0;
                }
            case GrpcFieldType.Bool:
                {
                    if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Error(path, $"should be true or false, not {Describe(value)}");
                    var v = value.GetBoolean();
                    writer.Varint(v ? 1UL : 0UL);
                    return !v;
                }
            case GrpcFieldType.String:
                {
                    if (value.ValueKind != JsonValueKind.String) throw Error(path, $"should be a string, not {Describe(value)}");
                    var text = value.GetString()!;
                    writer.Bytes(Encoding.UTF8.GetBytes(text));
                    return text.Length == 0;
                }
            case GrpcFieldType.Bytes:
                {
                    if (value.ValueKind != JsonValueKind.String) throw Error(path, $"should be base64 text, not {Describe(value)}");
                    var bytes = Base64(value.GetString()!, path);
                    writer.Bytes(bytes);
                    return bytes.Length == 0;
                }
            case GrpcFieldType.Enum:
                {
                    var number = EnumNumber(field.EnumType!, value, path);
                    writer.Varint((ulong)(long)number);
                    return number == 0;
                }
            default:
                throw Error(path, $"has the type {field.Type}, which is not a scalar");
        }
    }

    private static int EnumNumber(GrpcEnumType type, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var name = value.GetString()!;
            if (type.Values.FirstOrDefault(entry => entry.Name == name) is { } found) return found.Number;
            if (int.TryParse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            throw Error(path, $"is \"{name}\", which is not a value of {type.FullName}. Its values are: {string.Join(", ", type.Values.Take(12).Select(entry => entry.Name))}{(type.Values.Count > 12 ? ", …" : "")}");
        }
        if (value.ValueKind == JsonValueKind.Number) return (int)Integer(value, path, int.MinValue, int.MaxValue, "an enum value");
        throw Error(path, $"should be the name of a {type.FullName} value, not {Describe(value)}");
    }

    /// <summary>A whole number from a JSON number or string, as the mapping allows both; Int128 holds every 64-bit value signed or not.</summary>
    private static Int128 Integer(JsonElement value, string path, Int128 minimum, Int128 maximum, string what)
    {
        Int128 result;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var whole)) result = whole;
            else if (value.TryGetUInt64(out var unsigned)) result = unsigned;
            else if (decimal.TryParse(value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) && exact == decimal.Truncate(exact)) result = (Int128)exact;
            else throw Error(path, $"should be {what}, not {value.GetRawText()}");
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!.Trim();
            if (Int128.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) result = parsed;
            else if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) && exact == decimal.Truncate(exact)) result = (Int128)exact;
            else throw Error(path, $"should be {what}, not \"{value.GetString()}\"");
        }
        else throw Error(path, $"should be {what}, not {Describe(value)}");
        if (result < minimum || result > maximum) throw Error(path, $"is {result}, which is out of range: it should be {what}");
        return result;
    }

    private static double Real(JsonElement value, string path, bool single)
    {
        double result;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!value.TryGetDouble(out result) || !double.IsFinite(result)) throw Error(path, $"is {value.GetRawText()}, which is too large for a {(single ? "float" : "double")}");
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!.Trim();
            result = text switch
            {
                "NaN" => double.NaN,
                "Infinity" => double.PositiveInfinity,
                "-Infinity" => double.NegativeInfinity,
                _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw Error(path, $"should be a number, not \"{text}\""),
            };
        }
        else throw Error(path, $"should be a number, not {Describe(value)}");
        if (single && double.IsFinite(result) && Math.Abs(result) > float.MaxValue) throw Error(path, $"is {result.ToString(CultureInfo.InvariantCulture)}, which is too large for a {(single ? "float" : "double")}");
        return result;
    }

    private static byte[] Base64(string text, string path)
    {
        var standard = text.Trim().Replace('-', '+').Replace('_', '/');
        standard = standard.PadRight(standard.Length + (4 - standard.Length % 4) % 4, '=');
        try
        {
            return Convert.FromBase64String(standard);
        }
        catch (FormatException)
        {
            throw Error(path, "should be base64 text, such as \"aGVsbG8=\"");
        }
    }

    private static (long Seconds, int Nanos) ParseTimestamp(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.String || TimestampPattern().Match(element.GetString()!) is not { Success: true } match)
            throw Error(path, "is a Timestamp and should be RFC 3339 text, such as \"2026-12-18T09:30:00Z\"");
        var text = element.GetString()!;
        var fraction = match.Groups["fraction"].Value;
        var withoutFraction = fraction.Length == 0 ? text : text.Remove(match.Groups["fraction"].Index - 1, fraction.Length + 1);
        if (!DateTimeOffset.TryParse(withoutFraction, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
            throw Error(path, $"is \"{text}\", which is not a date and time that exists");
        var seconds = (moment.UtcTicks - Epoch.UtcTicks) / TimeSpan.TicksPerSecond;
        var nanos = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(9, '0'), CultureInfo.InvariantCulture);
        return (seconds, nanos);
    }

    private static (long Seconds, int Nanos) ParseDuration(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.String || DurationPattern().Match(element.GetString()!) is not { Success: true } match)
            throw Error(path, "is a Duration and should be seconds followed by s, such as \"1.5s\" or \"-30s\"");
        var negative = match.Groups["sign"].Success;
        if (!long.TryParse(match.Groups["seconds"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds > MaxDurationSeconds)
            throw Error(path, "is longer than the 10,000 years a Duration can hold");
        var fraction = match.Groups["fraction"].Value;
        var nanos = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(9, '0'), CultureInfo.InvariantCulture);
        return negative ? (-seconds, -nanos) : (seconds, nanos);
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(?:\.(?<fraction>\d{1,9}))?(?:[Zz]|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampPattern();

    [GeneratedRegex(@"^(?<sign>-)?(?<seconds>\d+)(?:\.(?<fraction>\d{1,9}))?s$", RegexOptions.CultureInvariant)]
    private static partial Regex DurationPattern();

    // ================================================================== binary to JSON

    /// <summary>Decodes a message into its JSON form.</summary>
    /// <param name="types">Looks up the type an <c>Any</c> holds; an Any of a type it does not know is shown as its bytes in base64.</param>
    /// <param name="emitDefaults">Also write fields that are at their default, which the mapping otherwise leaves out.</param>
    /// <exception cref="GrpcCodecException">The bytes are not valid protobuf.</exception>
    public static GrpcDecodedMessage Decode(GrpcMessageType type, ReadOnlyMemory<byte> bytes, GrpcProtoSet? types = null, bool emitDefaults = false)
    {
        var decoder = new Decoder(types, emitDefaults);
        var message = decoder.Read(type, bytes, 0);
        return new GrpcDecodedMessage(decoder.ToJson(message, 0), decoder.Unknown);
    }

    /// <summary>A message as read off the wire, before it is written as JSON. Fields set twice keep the last value; messages merge.</summary>
    private sealed class Decoded(GrpcMessageType type)
    {
        public GrpcMessageType Type { get; } = type;
        public Dictionary<GrpcField, object> Singles { get; } = [];
        public Dictionary<GrpcField, List<object>> Repeated { get; } = [];

        public void Set(GrpcField field, object value)
        {
            if (field.Oneof is { } oneof)
                foreach (var other in Type.Fields.Where(other => other.Oneof == oneof && other != field)) Singles.Remove(other);
            Singles[field] = value;
        }

        public void Add(GrpcField field, object value)
        {
            if (!Repeated.TryGetValue(field, out var list)) Repeated[field] = list = [];
            list.Add(value);
        }
    }

    private sealed class Decoder(GrpcProtoSet? types, bool emitDefaults)
    {
        public int Unknown { get; private set; }

        public Decoded Read(GrpcMessageType type, ReadOnlyMemory<byte> bytes, int depth, Decoded? into = null)
        {
            if (depth > MaxDepth) throw new GrpcCodecException("The message is not valid protobuf: it nests deeper than " + MaxDepth + " levels.", "");
            var message = into ?? new Decoded(type);
            var reader = new GrpcWireReader(bytes);
            while (!reader.AtEnd)
            {
                var (number, wire) = reader.Tag();
                var field = type.FieldByNumber(number);
                if (field is null || !Accepts(field, wire))
                {
                    Unknown++;
                    reader.Skip(number, wire, depth);
                    continue;
                }
                if (field.IsRepeated && wire == GrpcWireType.LengthDelimited && IsPackable(field.Type))
                {
                    var packed = new GrpcWireReader(reader.LengthDelimited());
                    while (!packed.AtEnd) message.Add(field, Scalar(field, packed, WireTypeOf(field.Type)));
                    continue;
                }
                object value;
                if (field.IsMessage)
                {
                    var body = wire == GrpcWireType.StartGroup ? reader.Group(number, depth) : reader.LengthDelimited();
                    // A message field seen twice is merged, as the reference implementation does.
                    var existing = !field.IsRepeated && message.Singles.TryGetValue(field, out var earlier) ? (Decoded)earlier : null;
                    value = Read(field.MessageType!, body, depth + 1, existing);
                }
                else value = Scalar(field, reader, wire);
                if (field.IsRepeated) message.Add(field, value);
                else message.Set(field, value);
            }
            return message;
        }

        private static bool Accepts(GrpcField field, GrpcWireType wire) =>
            wire == WireTypeOf(field.Type) || field.IsRepeated && wire == GrpcWireType.LengthDelimited && IsPackable(field.Type);

        private static object Scalar(GrpcField field, GrpcWireReader reader, GrpcWireType wire) => field.Type switch
        {
            GrpcFieldType.Int32 => (object)(int)reader.Varint(),
            GrpcFieldType.Int64 => (long)reader.Varint(),
            GrpcFieldType.UInt32 => (uint)reader.Varint(),
            GrpcFieldType.UInt64 => reader.Varint(),
            GrpcFieldType.SInt32 => GrpcWireReader.ZigZag32((uint)reader.Varint()),
            GrpcFieldType.SInt64 => GrpcWireReader.ZigZag64(reader.Varint()),
            GrpcFieldType.Bool => reader.Varint() != 0,
            GrpcFieldType.Enum => (int)reader.Varint(),
            GrpcFieldType.Fixed32 => reader.Fixed32(),
            GrpcFieldType.SFixed32 => (int)reader.Fixed32(),
            GrpcFieldType.Float => BitConverter.UInt32BitsToSingle(reader.Fixed32()),
            GrpcFieldType.Fixed64 => reader.Fixed64(),
            GrpcFieldType.SFixed64 => (long)reader.Fixed64(),
            GrpcFieldType.Double => BitConverter.UInt64BitsToDouble(reader.Fixed64()),
            GrpcFieldType.String => Encoding.UTF8.GetString(reader.LengthDelimited().Span),
            GrpcFieldType.Bytes => reader.LengthDelimited().ToArray(),
            _ => throw new GrpcCodecException($"The field {field.Name} has the wire type {wire}, which does not fit {field.Type}.", field.Name),
        };

        public JsonNode? ToJson(Decoded message, int depth)
        {
            if (TryWellKnown(message, depth, out var wellKnown)) return wellKnown;
            var json = new JsonObject();
            foreach (var field in message.Type.Fields)
            {
                if (field.IsRepeated)
                {
                    var items = message.Repeated.GetValueOrDefault(field);
                    if (items is null or { Count: 0 })
                    {
                        if (emitDefaults) json[field.JsonName] = field.IsMap ? new JsonObject() : new JsonArray();
                        continue;
                    }
                    if (field.IsMap)
                    {
                        var map = new JsonObject();
                        var keyField = field.MessageType!.FieldByNumber(1)!;
                        var valueField = field.MessageType.FieldByNumber(2)!;
                        foreach (Decoded entry in items)
                        {
                            var key = entry.Singles.TryGetValue(keyField, out var k) ? k : DefaultOf(keyField);
                            var keyText = key switch { bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => key?.ToString() ?? "" };
                            map[keyText] = entry.Singles.TryGetValue(valueField, out var v) ? Value(valueField, v, depth) : DefaultJson(valueField, depth);
                        }
                        json[field.JsonName] = map;
                        continue;
                    }
                    var array = new JsonArray();
                    foreach (var item in items) array.Add(Value(field, item, depth));
                    json[field.JsonName] = array;
                    continue;
                }
                if (message.Singles.TryGetValue(field, out var value))
                {
                    if (field.HasPresence || emitDefaults || !IsDefault(value)) json[field.JsonName] = Value(field, value, depth);
                }
                else if (emitDefaults && !field.HasPresence) json[field.JsonName] = DefaultJson(field, depth);
            }
            return json;
        }

        private JsonNode? Value(GrpcField field, object value, int depth)
        {
            if (value is Decoded nested) return ToJson(nested, depth + 1);
            return ScalarJson(field, value);
        }

        private JsonNode? DefaultJson(GrpcField field, int depth) =>
            field.IsMessage ? field.MessageType!.FullName == "google.protobuf.Value" ? null : ToJson(new Decoded(field.MessageType!), depth + 1) : ScalarJson(field, DefaultOf(field));

        private bool TryWellKnown(Decoded message, int depth, out JsonNode? json)
        {
            json = WellKnownJson(message, depth, out var known);
            return known;
        }

        private JsonNode? WellKnownJson(Decoded message, int depth, out bool known)
        {
            known = true;
            var type = message.Type;
            object? Get(int number) => type.FieldByNumber(number) is { } field && message.Singles.TryGetValue(field, out var value) ? value : null;
            switch (type.FullName)
            {
                case "google.protobuf.Timestamp":
                    {
                        var seconds = (long?)Get(1) ?? 0;
                        var nanos = (int?)Get(2) ?? 0;
                        if (seconds is < MinTimestampSeconds or > MaxTimestampSeconds || nanos is < 0 or > 999_999_999) return JsonValue.Create($"<invalid timestamp: {seconds}s {nanos}ns>");
                        var moment = Epoch.AddSeconds(seconds).UtcDateTime;
                        return JsonValue.Create(moment.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss", CultureInfo.InvariantCulture) + Fraction(nanos) + "Z");
                    }
                case "google.protobuf.Duration":
                    {
                        var seconds = (long?)Get(1) ?? 0;
                        var nanos = (int?)Get(2) ?? 0;
                        var negative = seconds < 0 || nanos < 0;
                        return JsonValue.Create((negative ? "-" : "") + Math.Abs(seconds).ToString(CultureInfo.InvariantCulture) + Fraction(Math.Abs(nanos)) + "s");
                    }
                case "google.protobuf.DoubleValue" or "google.protobuf.FloatValue" or "google.protobuf.Int64Value" or "google.protobuf.UInt64Value" or "google.protobuf.Int32Value"
                    or "google.protobuf.UInt32Value" or "google.protobuf.BoolValue" or "google.protobuf.StringValue" or "google.protobuf.BytesValue":
                    {
                        var field = type.FieldByNumber(1);
                        if (field is null)
                        {
                            known = false;
                            return null;
                        }
                        return ScalarJson(field, Get(1) ?? DefaultOf(field));
                    }
                case "google.protobuf.Empty":
                    return new JsonObject();
                case "google.protobuf.FieldMask":
                    {
                        var field = type.FieldByNumber(1);
                        var paths = field is null ? [] : message.Repeated.GetValueOrDefault(field) ?? [];
                        return JsonValue.Create(string.Join(",", paths.Cast<string>().Select(path => string.Join(".", path.Split('.').Select(GrpcProtoSet.JsonNameOf)))));
                    }
                case "google.protobuf.Struct":
                    {
                        var json = new JsonObject();
                        var field = type.FieldByNumber(1);
                        if (field is null) return json;
                        foreach (Decoded entry in message.Repeated.GetValueOrDefault(field) ?? [])
                        {
                            var key = entry.Type.FieldByNumber(1) is { } keyField && entry.Singles.TryGetValue(keyField, out var k) ? (string)k : "";
                            json[key] = entry.Type.FieldByNumber(2) is { } valueField && entry.Singles.TryGetValue(valueField, out var v) ? ToJson((Decoded)v, depth + 1) : null;
                        }
                        return json;
                    }
                case "google.protobuf.Value":
                    {
                        foreach (var (field, value) in message.Singles)
                        {
                            return field.Number switch
                            {
                                1 => null,
                                2 => ScalarJson(field, value),
                                3 or 4 => ScalarJson(field, value),
                                _ => ToJson((Decoded)value, depth + 1),
                            };
                        }
                        return null;
                    }
                case "google.protobuf.ListValue":
                    {
                        var array = new JsonArray();
                        if (type.FieldByNumber(1) is { } field)
                            foreach (Decoded item in message.Repeated.GetValueOrDefault(field) ?? []) array.Add(ToJson(item, depth + 1));
                        return array;
                    }
                case "google.protobuf.Any":
                    {
                        var url = Get(1) as string ?? "";
                        var bytes = Get(2) as byte[] ?? [];
                        if (url.Length == 0 && bytes.Length == 0) return new JsonObject();
                        var name = url[(url.LastIndexOf('/') + 1)..];
                        if (types?.FindMessage(name) is { } packed)
                        {
                            try
                            {
                                var inner = ToJson(Read(packed, bytes, depth + 1), depth + 1);
                                if (IsWellKnown(packed.FullName)) return new JsonObject { ["@type"] = url, ["value"] = inner };
                                var any = new JsonObject { ["@type"] = url };
                                foreach (var (key, value) in inner!.AsObject().ToList())
                                {
                                    inner.AsObject().Remove(key);
                                    any[key] = value;
                                }
                                return any;
                            }
                            catch (GrpcCodecException) { }
                        }
                        return new JsonObject { ["@type"] = url, ["value"] = Convert.ToBase64String(bytes) };
                    }
                default:
                    known = false;
                    return null;
            }
        }

        private static string Fraction(int nanos) =>
            nanos == 0 ? "" : nanos % 1_000_000 == 0 ? "." + (nanos / 1_000_000).ToString("000", CultureInfo.InvariantCulture)
            : nanos % 1000 == 0 ? "." + (nanos / 1000).ToString("000000", CultureInfo.InvariantCulture) : "." + nanos.ToString("000000000", CultureInfo.InvariantCulture);

        private static JsonNode? ScalarJson(GrpcField field, object value) => value switch
        {
            int number when field.Type == GrpcFieldType.Enum => field.EnumType?.NameOf(number) is { } name ? JsonValue.Create(name) : JsonValue.Create(number),
            int number => JsonValue.Create(number),
            uint number => JsonValue.Create(number),
            long number => JsonValue.Create(number.ToString(CultureInfo.InvariantCulture)),
            ulong number => JsonValue.Create(number.ToString(CultureInfo.InvariantCulture)),
            bool flag => JsonValue.Create(flag),
            float real => float.IsNaN(real) ? JsonValue.Create("NaN") : float.IsPositiveInfinity(real) ? JsonValue.Create("Infinity") : float.IsNegativeInfinity(real) ? JsonValue.Create("-Infinity") : JsonValue.Create(real),
            double real => double.IsNaN(real) ? JsonValue.Create("NaN") : double.IsPositiveInfinity(real) ? JsonValue.Create("Infinity") : double.IsNegativeInfinity(real) ? JsonValue.Create("-Infinity") : JsonValue.Create(real),
            string text => JsonValue.Create(text),
            byte[] bytes => JsonValue.Create(Convert.ToBase64String(bytes)),
            _ => null,
        };

        private static bool IsDefault(object value) => value switch
        {
            int number => number == 0,
            uint number => number == 0,
            long number => number == 0,
            ulong number => number == 0,
            bool flag => !flag,
            float real => BitConverter.SingleToUInt32Bits(real) == 0,
            double real => BitConverter.DoubleToUInt64Bits(real) == 0,
            string text => text.Length == 0,
            byte[] bytes => bytes.Length == 0,
            _ => false,
        };
    }

    private static object DefaultOf(GrpcField field) => field.Type switch
    {
        GrpcFieldType.Int32 or GrpcFieldType.SInt32 or GrpcFieldType.SFixed32 or GrpcFieldType.Enum => 0,
        GrpcFieldType.UInt32 or GrpcFieldType.Fixed32 => 0u,
        GrpcFieldType.Int64 or GrpcFieldType.SInt64 or GrpcFieldType.SFixed64 => 0L,
        GrpcFieldType.UInt64 or GrpcFieldType.Fixed64 => 0UL,
        GrpcFieldType.Bool => false,
        GrpcFieldType.Float => 0f,
        GrpcFieldType.Double => 0d,
        GrpcFieldType.Bytes => Array.Empty<byte>(),
        _ => "",
    };

    // ================================================================== shared

    internal static GrpcWireType WireTypeOf(GrpcFieldType type) => type switch
    {
        GrpcFieldType.Double or GrpcFieldType.Fixed64 or GrpcFieldType.SFixed64 => GrpcWireType.Fixed64,
        GrpcFieldType.Float or GrpcFieldType.Fixed32 or GrpcFieldType.SFixed32 => GrpcWireType.Fixed32,
        GrpcFieldType.String or GrpcFieldType.Bytes or GrpcFieldType.Message => GrpcWireType.LengthDelimited,
        GrpcFieldType.Group => GrpcWireType.StartGroup,
        _ => GrpcWireType.Varint,
    };

    private static bool IsPackable(GrpcFieldType type) => type is not (GrpcFieldType.String or GrpcFieldType.Bytes or GrpcFieldType.Message or GrpcFieldType.Group);

    /// <summary>The well-known types that have a JSON form of their own.</summary>
    public static bool IsWellKnown(string fullName) => fullName.StartsWith("google.protobuf.", StringComparison.Ordinal) && fullName[16..] is
        "Timestamp" or "Duration" or "DoubleValue" or "FloatValue" or "Int64Value" or "UInt64Value" or "Int32Value" or "UInt32Value" or "BoolValue" or "StringValue"
        or "BytesValue" or "Empty" or "FieldMask" or "Struct" or "Value" or "ListValue" or "Any";

    /// <summary>The type URL an Any carries for a message type.</summary>
    public static string TypeUrlOf(GrpcMessageType type) => TypeUrlPrefix + type.FullName;

    private static string SnakeCase(string path) => string.Join(".", path.Split('.').Select(segment =>
    {
        var builder = new StringBuilder(segment.Length + 4);
        foreach (var c in segment)
        {
            if (char.IsAsciiLetterUpper(c)) builder.Append('_').Append(char.ToLowerInvariant(c));
            else builder.Append(c);
        }
        return builder.ToString();
    }));

    private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    private static string FieldList(GrpcMessageType type) =>
        type.Fields.Count == 0 ? "(none)" : string.Join(", ", type.Fields.Take(15).Select(field => field.JsonName)) + (type.Fields.Count > 15 ? ", …" : "");

    private static string Describe(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => "the string " + Shorten(value.GetRawText()),
        JsonValueKind.Number => "the number " + value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => "nothing",
    };

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..57] + "…\"";

    private static GrpcCodecException Error(string path, string problem) =>
        new((path.Length == 0 ? "The message " : path + " ") + problem + ".", path);
}
