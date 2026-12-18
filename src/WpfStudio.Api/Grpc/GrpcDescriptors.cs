namespace WpfStudio.Api.Grpc;

/// <summary>The wire types of protobuf fields, numbered as in <c>descriptor.proto</c>.</summary>
public enum GrpcFieldType
{
    Double = 1, Float = 2, Int64 = 3, UInt64 = 4, Int32 = 5, Fixed64 = 6, Fixed32 = 7, Bool = 8, String = 9, Group = 10,
    Message = 11, Bytes = 12, UInt32 = 13, Enum = 14, SFixed32 = 15, SFixed64 = 16, SInt32 = 17, SInt64 = 18,
}

/// <summary>How a method exchanges messages.</summary>
public enum GrpcMethodKind { Unary, ServerStreaming, ClientStreaming, Bidirectional }

/// <summary>One field of a message type.</summary>
public sealed class GrpcField
{
    public required string Name { get; init; }
    /// <summary>The lowerCamelCase name the JSON mapping writes; the proto name is read too.</summary>
    public required string JsonName { get; init; }
    public required int Number { get; init; }
    public required GrpcFieldType Type { get; init; }
    public bool IsRepeated { get; init; }
    /// <summary>A proto2 <c>required</c> field.</summary>
    public bool IsRequired { get; init; }
    /// <summary>Whether an unset field is told apart from one set to its default: messages, oneof members, proto2 fields and proto3 <c>optional</c> ones.</summary>
    public bool HasPresence { get; init; }
    /// <summary>The name of the oneof this field belongs to; null when it is in none (a proto3 <c>optional</c> field's synthetic oneof does not count).</summary>
    public string? Oneof { get; init; }
    /// <summary>A proto2 <c>[default = …]</c>, as written in the .proto file.</summary>
    public string? DefaultValue { get; init; }
    /// <summary>Repeated scalars are written packed: the proto3 default, or <c>[packed = true]</c> in proto2.</summary>
    public bool IsPacked { get; init; }
    /// <summary>The full name of a message or enum type, without the leading dot.</summary>
    public string TypeName { get; init; } = "";
    public GrpcMessageType? MessageType { get; internal set; }
    public GrpcEnumType? EnumType { get; internal set; }
    public bool IsMap => IsRepeated && MessageType is { IsMapEntry: true };
    public bool IsMessage => Type is GrpcFieldType.Message or GrpcFieldType.Group;
}

/// <summary>A message type and its fields.</summary>
public sealed class GrpcMessageType
{
    private Dictionary<int, GrpcField>? _byNumber;
    private Dictionary<string, GrpcField>? _byName;

    public required string FullName { get; init; }
    public string Name => FullName[(FullName.LastIndexOf('.') + 1)..];
    public List<GrpcField> Fields { get; } = [];
    /// <summary>The real oneofs, in declaration order.</summary>
    public List<string> Oneofs { get; } = [];
    /// <summary>The hidden entry type of a <c>map&lt;K, V&gt;</c> field: key is field 1 and value field 2.</summary>
    public bool IsMapEntry { get; init; }

    public GrpcField? FieldByNumber(int number) => (_byNumber ??= Fields.ToDictionary(field => field.Number)).GetValueOrDefault(number);

    /// <summary>A field by its JSON name or its proto name, as the JSON mapping reads both.</summary>
    public GrpcField? FieldByName(string name)
    {
        if (_byName is null)
        {
            var names = new Dictionary<string, GrpcField>(StringComparer.Ordinal);
            foreach (var field in Fields) names.TryAdd(field.Name, field);
            foreach (var field in Fields) names.TryAdd(field.JsonName, field);
            _byName = names;
        }
        return _byName.GetValueOrDefault(name);
    }

    public override string ToString() => FullName;
}

public sealed record GrpcEnumValue(string Name, int Number);

/// <summary>An enum type and its values.</summary>
public sealed class GrpcEnumType
{
    public required string FullName { get; init; }
    public List<GrpcEnumValue> Values { get; } = [];
    public string? NameOf(int number) => Values.FirstOrDefault(value => value.Number == number)?.Name;
    public override string ToString() => FullName;
}

/// <summary>A service and the methods it offers.</summary>
public sealed class GrpcService
{
    public required string FullName { get; init; }
    public string Name => FullName[(FullName.LastIndexOf('.') + 1)..];
    public List<GrpcMethod> Methods { get; } = [];
    public GrpcMethod? Method(string name) => Methods.FirstOrDefault(method => method.Name == name);
    public override string ToString() => FullName;
}

/// <summary>A method of a service: what it takes, what it returns, and whether either side streams.</summary>
public sealed class GrpcMethod
{
    public required string Name { get; init; }
    public required GrpcService Service { get; init; }
    public required GrpcMessageType Input { get; init; }
    public required GrpcMessageType Output { get; init; }
    public bool ClientStreaming { get; init; }
    public bool ServerStreaming { get; init; }

    public GrpcMethodKind Kind => (ClientStreaming, ServerStreaming) switch
    {
        (false, false) => GrpcMethodKind.Unary,
        (false, true) => GrpcMethodKind.ServerStreaming,
        (true, false) => GrpcMethodKind.ClientStreaming,
        _ => GrpcMethodKind.Bidirectional,
    };

    /// <summary>The HTTP/2 path the call is posted to: <c>/package.Service/Method</c>.</summary>
    public string Path => "/" + Service.FullName + "/" + Name;

    /// <summary>What a method list shows: <c>GetOrder (unary)</c>, <c>Watch (server stream)</c>.</summary>
    public string Label => Name + " (" + KindText(Kind) + ")";

    /// <summary>Whether this client can call it: unary and server-streaming methods only.</summary>
    public bool CanCall => !ClientStreaming;

    /// <summary>Why <see cref="CanCall"/> is false, in a sentence; empty when it can be called.</summary>
    public string CannotCallReason => Kind switch
    {
        GrpcMethodKind.ClientStreaming => Name + " takes a stream of messages from the client, which the API client cannot send yet. It calls unary and server-streaming methods.",
        GrpcMethodKind.Bidirectional => Name + " streams messages both ways, which the API client cannot do yet. It calls unary and server-streaming methods.",
        _ => "",
    };

    public static string KindText(GrpcMethodKind kind) => kind switch
    {
        GrpcMethodKind.Unary => "unary",
        GrpcMethodKind.ServerStreaming => "server stream",
        GrpcMethodKind.ClientStreaming => "client stream",
        _ => "bidirectional stream",
    };

    public override string ToString() => Path;
}

/// <summary>A problem in a .proto file, where it is.</summary>
public sealed record GrpcProtoError(string File, int Line, int Column, string Message)
{
    public override string ToString() => Line > 0 ? $"{File}, line {Line}: {Message}" : $"{File}: {Message}";
}

/// <summary>A .proto file could not be used, or the descriptors a server returned could not be read.</summary>
public sealed class GrpcDescriptorException : Exception
{
    public GrpcDescriptorException() { }
    public GrpcDescriptorException(string message) : base(message) { }
    public GrpcDescriptorException(string message, Exception inner) : base(message, inner) { }
    public GrpcDescriptorException(string message, IReadOnlyList<GrpcProtoError> errors) : base(message) => Errors = errors;
    public IReadOnlyList<GrpcProtoError> Errors { get; } = [];
}
