using System.Globalization;
using System.Text.Json.Nodes;

namespace WpfStudio.Api.Grpc;

/// <summary>
/// A request message with every field present and a harmless value of its type, to be edited rather than typed from
/// nothing: <c>""</c>, <c>0</c>, <c>false</c>, the first enum value, one element in a list, one entry in a map, the
/// first member of each oneof. Nested messages stop at <see cref="MaxDepth"/>, so a type that contains itself ends.
/// </summary>
public static class GrpcTemplate
{
    public const int MaxDepth = 3;

    public static string For(GrpcMessageType type) => GrpcCodec.Format(Message(type, 1));

    public static JsonNode? Message(GrpcMessageType type, int depth)
    {
        if (WellKnown(type, depth, out var known)) return known;
        var json = new JsonObject();
        if (depth > MaxDepth) return json;
        var oneofs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in type.Fields)
        {
            if (field.Oneof is { } oneof && !oneofs.Add(oneof)) continue;
            json[field.JsonName] = Field(field, depth);
        }
        return json;
    }

    private static JsonNode? Field(GrpcField field, int depth)
    {
        if (field.IsMap)
        {
            var key = field.MessageType!.FieldByNumber(1)!;
            var value = field.MessageType.FieldByNumber(2)!;
            var keyText = key.Type switch { GrpcFieldType.String => "key", GrpcFieldType.Bool => "false", _ => "0" };
            return new JsonObject { [keyText] = Single(value, depth) };
        }
        var single = Single(field, depth);
        return field.IsRepeated ? new JsonArray(single) : single;
    }

    private static JsonNode? Single(GrpcField field, int depth)
    {
        if (field.IsMessage) return Message(field.MessageType!, depth + 1);
        if (field.DefaultValue is { } declared && Declared(field, declared) is { } fromDefault) return fromDefault;
        return field.Type switch
        {
            GrpcFieldType.String => JsonValue.Create(""),
            GrpcFieldType.Bytes => JsonValue.Create(""),
            GrpcFieldType.Bool => JsonValue.Create(false),
            GrpcFieldType.Enum => JsonValue.Create(field.EnumType!.Values.FirstOrDefault()?.Name ?? "0"),
            GrpcFieldType.Int64 or GrpcFieldType.UInt64 or GrpcFieldType.SInt64 or GrpcFieldType.Fixed64 or GrpcFieldType.SFixed64 => JsonValue.Create("0"),
            _ => JsonValue.Create(0),
        };
    }

    /// <summary>A proto2 <c>[default = …]</c> in its JSON form.</summary>
    private static JsonNode? Declared(GrpcField field, string text) => field.Type switch
    {
        GrpcFieldType.String => JsonValue.Create(text),
        GrpcFieldType.Bool => JsonValue.Create(text == "true"),
        GrpcFieldType.Enum => JsonValue.Create(text),
        GrpcFieldType.Bytes => null,
        GrpcFieldType.Int64 or GrpcFieldType.UInt64 or GrpcFieldType.SInt64 or GrpcFieldType.Fixed64 or GrpcFieldType.SFixed64 => JsonValue.Create(text),
        GrpcFieldType.Float or GrpcFieldType.Double => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) && double.IsFinite(real) ? JsonValue.Create(real) : JsonValue.Create(text),
        _ => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? JsonValue.Create(whole) : null,
    };

    private static bool WellKnown(GrpcMessageType type, int depth, out JsonNode? json)
    {
        json = type.FullName switch
        {
            "google.protobuf.Timestamp" => JsonValue.Create("1970-01-01T00:00:00Z"),
            "google.protobuf.Duration" => JsonValue.Create("0s"),
            "google.protobuf.DoubleValue" or "google.protobuf.FloatValue" or "google.protobuf.Int32Value" or "google.protobuf.UInt32Value" => JsonValue.Create(0),
            "google.protobuf.Int64Value" or "google.protobuf.UInt64Value" => JsonValue.Create("0"),
            "google.protobuf.BoolValue" => JsonValue.Create(false),
            "google.protobuf.StringValue" or "google.protobuf.BytesValue" or "google.protobuf.FieldMask" => JsonValue.Create(""),
            "google.protobuf.Empty" or "google.protobuf.Struct" or "google.protobuf.Any" => new JsonObject(),
            "google.protobuf.ListValue" => new JsonArray(),
            _ => null,
        };
        if (json is not null) return true;
        // A Value can be anything; null is the harmless one.
        return type.FullName == "google.protobuf.Value" && depth > 0;
    }
}
