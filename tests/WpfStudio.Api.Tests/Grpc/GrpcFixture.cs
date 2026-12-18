using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Tests.Grpc.Proto;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>The test .proto files, read once by the codec under test, and the reference JSON formatter and parser.</summary>
internal static class GrpcFixture
{
    public static string ProtoFolder => Path.Combine(AppContext.BaseDirectory, "Grpc", "Protos");
    public static string OrdersProto => Path.Combine(ProtoFolder, "orders.proto");
    public static string LegacyProto => Path.Combine(ProtoFolder, "legacy.proto");

    private static readonly Lazy<GrpcProtoSet> LazySet = new(() => GrpcProtoSet.Load([OrdersProto, LegacyProto], [ProtoFolder]));
    public static GrpcProtoSet Set => LazySet.Value;
    public static GrpcMessageType OrderType => Set.FindMessage("shop.Order")!;
    public static GrpcMessageType ItemType => Set.FindMessage("legacy.Item")!;

    /// <summary>Knows the types an Any in the tests can hold, as the reference formatter must be told.</summary>
    public static TypeRegistry Registry { get; } = TypeRegistry.FromMessages(Order.Descriptor, Line.Descriptor, Timestamp.Descriptor, Duration.Descriptor, Struct.Descriptor);
    public static JsonFormatter Formatter { get; } = new(JsonFormatter.Settings.Default.WithTypeRegistry(Registry));
    public static JsonParser Parser { get; } = new(JsonParser.Settings.Default.WithTypeRegistry(Registry));
}
