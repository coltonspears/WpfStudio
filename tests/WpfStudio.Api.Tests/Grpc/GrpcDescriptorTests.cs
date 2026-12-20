using System.Text.Json.Nodes;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Tests.Grpc.Proto;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>Services, methods and message shapes read from .proto files, and the request template built from them.</summary>
public sealed class GrpcDescriptorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfstudio-grpc-" + Guid.NewGuid().ToString("N")[..8]);

    public GrpcDescriptorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void ServicesAndMethodsAreListedWithHowTheyStream()
    {
        var service = GrpcFixture.Set.FindService("shop.Orders")!;
        Assert.Equal(["GetOrder", "Echo", "Fail", "Watch", "Slow", "Big", "Upload", "Chat"], service.Methods.Select(method => method.Name));
        Assert.Equal("GetOrder (unary)", service.Method("GetOrder")!.Label);
        Assert.Equal("Watch (server stream)", service.Method("Watch")!.Label);
        Assert.Equal("/shop.Orders/GetOrder", service.Method("GetOrder")!.Path);
        Assert.Equal("shop.GetOrderRequest", service.Method("GetOrder")!.Input.FullName);
        Assert.False(service.Method("Upload")!.CanCall);
        Assert.False(service.Method("Chat")!.CanCall);
        Assert.Contains("cannot", service.Method("Chat")!.CannotCallReason, StringComparison.Ordinal);
        Assert.True(service.Method("Watch")!.CanCall);
    }

    [Fact]
    public void ImportsFromAnotherFolderAndTheWellKnownTypesResolve()
    {
        var order = GrpcFixture.OrderType;
        Assert.Equal("shop.common.Money", order.FieldByName("total")!.MessageType!.FullName);
        Assert.Equal("google.protobuf.Timestamp", order.FieldByName("placedAt")!.MessageType!.FullName);
        Assert.Contains("shop/common.proto", GrpcFixture.Set.Files);
    }

    [Fact]
    public void NestedTypesMapsAndOneofsAreDescribed()
    {
        var order = GrpcFixture.OrderType;
        Assert.Equal("shop.Order.Note", order.FieldByName("note")!.MessageType!.FullName);
        Assert.True(order.FieldByName("labels")!.IsMap);
        Assert.True(order.FieldByName("lines_by_number")!.IsMap);
        Assert.False(order.FieldByName("lines")!.IsMap);
        Assert.Equal(["payment"], order.Oneofs.Where(name => !name.StartsWith('_')));
        Assert.Equal("payment", order.FieldByName("voucher")!.Oneof);
        // A proto3 optional field has presence but sits in no real oneof.
        var priority = order.FieldByName("priority")!;
        Assert.Null(priority.Oneof);
        Assert.True(priority.HasPresence);
        Assert.False(order.FieldByName("id")!.HasPresence);
        Assert.Equal("customerName", order.FieldByName("customer_name")!.JsonName);
        Assert.True(order.FieldByName("counts")!.IsPacked);
    }

    [Fact]
    public void Proto2RequiredDefaultsAndPackingAreRead()
    {
        var item = GrpcFixture.ItemType;
        Assert.True(item.FieldByName("name")!.IsRequired);
        Assert.Equal("5", item.FieldByName("count")!.DefaultValue);
        Assert.Equal("blue", item.FieldByName("colour")!.DefaultValue);
        Assert.True(item.FieldByName("packed_values")!.IsPacked);
        Assert.False(item.FieldByName("values")!.IsPacked);
        Assert.True(item.FieldByName("count")!.HasPresence);
    }

    [Fact]
    public void ASyntaxErrorIsReportedWithItsFileAndLine()
    {
        var path = Write("broken.proto", "syntax = \"proto3\";\npackage p;\nmessage M {\n  string a = 1\n  int32 b = 2;\n}\n");
        var exception = Assert.Throws<GrpcDescriptorException>(() => GrpcProtoSet.Load([path]));
        var error = Assert.Single(exception.Errors);
        Assert.Equal(path, error.File);
        Assert.Equal(5, error.Line);
        Assert.Contains("line 5", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingImportNamesTheFileThatImportsIt()
    {
        var path = Write("needs.proto", "syntax = \"proto3\";\nimport \"missing/other.proto\";\nmessage M { other.T t = 1; }\n");
        var exception = Assert.Throws<GrpcDescriptorException>(() => GrpcProtoSet.Load([path]));
        Assert.Contains(exception.Errors, error => error.File == path && error.Line == 2);
    }

    [Fact]
    public void AMissingFileSaysSo()
    {
        var exception = Assert.Throws<GrpcDescriptorException>(() => GrpcProtoSet.Load([Path.Combine(_folder, "gone.proto")]));
        Assert.Contains("could not be found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFilesOwnFolderIsAnImportFolderAndPathsWithSpacesWork()
    {
        Write("with space/dep.proto", "syntax = \"proto3\";\npackage dep;\nmessage D { int32 x = 1; }\n");
        var main = Write("with space/main.proto", "syntax = \"proto3\";\npackage m;\nimport \"dep.proto\";\nservice S { rpc Get(dep.D) returns (dep.D); }\n");
        var set = GrpcProtoSet.Load([main]);
        Assert.Equal("dep.D", set.FindMethod("m.S", "Get")!.Input.FullName);
    }

    [Fact]
    public void ReflectionDescriptorsAreReadAndTheirDependenciesFound()
    {
        // The reference implementation's own descriptors, as a server's reflection returns them.
        var bytes = new[] { OrdersReflection.Descriptor, CommonReflection.Descriptor, Google.Protobuf.WellKnownTypes.TimestampReflection.Descriptor, Google.Protobuf.WellKnownTypes.DurationReflection.Descriptor,
            Google.Protobuf.WellKnownTypes.AnyReflection.Descriptor, Google.Protobuf.WellKnownTypes.EmptyReflection.Descriptor, Google.Protobuf.WellKnownTypes.FieldMaskReflection.Descriptor,
            Google.Protobuf.WellKnownTypes.StructReflection.Descriptor, Google.Protobuf.WellKnownTypes.WrappersReflection.Descriptor }
            .Select(file => file.SerializedData.ToByteArray()).ToList();
        var (name, dependencies) = GrpcProtoSet.NameAndDependencies(bytes[0]);
        Assert.Equal("orders.proto", name);
        Assert.Contains("shop/common.proto", dependencies);
        var set = GrpcProtoSet.FromFileDescriptors(bytes);
        Assert.Equal("shop.Order", set.FindMethod("shop.Orders", "Echo")!.Output.FullName);
    }

    [Fact]
    public void ReflectionDescriptorsThatLackAnImportSayWhichType()
    {
        var exception = Assert.Throws<GrpcDescriptorException>(() => GrpcProtoSet.FromFileDescriptors([OrdersReflection.Descriptor.SerializedData.ToByteArray()]));
        Assert.Contains("is not described", exception.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- template

    [Fact]
    public void TheTemplateHasEveryFieldWithAHarmlessValue()
    {
        var json = JsonNode.Parse(GrpcTemplate.For(GrpcFixture.OrderType))!.AsObject();
        Assert.Equal("0", json["id"]!.GetValue<string>());
        Assert.Equal("", json["customerName"]!.GetValue<string>());
        Assert.Equal("STATUS_UNKNOWN", json["status"]!.GetValue<string>());
        Assert.Single(json["lines"]!.AsArray());
        Assert.Equal(0, json["lines"]![0]!["quantity"]!.GetValue<int>());
        Assert.Equal("""{"key":""}""", json["labels"]!.ToJsonString());
        Assert.Equal("1970-01-01T00:00:00Z", json["placedAt"]!.GetValue<string>());
        Assert.False(json["urgent"]!.GetValue<bool>());
        // Only the first member of the oneof.
        Assert.True(json.ContainsKey("card"));
        Assert.False(json.ContainsKey("voucher"));
        Assert.False(json.ContainsKey("credit"));
        var everyField = GrpcFixture.OrderType.Fields.Where(field => field.Oneof is null).Select(field => field.JsonName);
        Assert.All(everyField, name => Assert.True(json.ContainsKey(name), name + " is missing"));
    }

    [Fact]
    public void TheTemplateStopsRecursionAtDepthThree()
    {
        var json = JsonNode.Parse(GrpcTemplate.For(GrpcFixture.OrderType))!;
        Assert.NotEmpty(json["parent"]!["parent"]!.AsObject());
        Assert.Empty(json["parent"]!["parent"]!["parent"]!.AsObject());
    }

    [Fact]
    public void TheTemplateIsAValidMessageAndProto2DefaultsAreUsed()
    {
        var bytes = GrpcCodec.Encode(GrpcFixture.OrderType, GrpcTemplate.For(GrpcFixture.OrderType), GrpcFixture.Set);
        Assert.NotNull(Order.Parser.ParseFrom(bytes));
        var item = JsonNode.Parse(GrpcTemplate.For(GrpcFixture.ItemType))!;
        Assert.Equal(5, item["count"]!.GetValue<long>());
        Assert.Equal("blue", item["colour"]!.GetValue<string>());
        Assert.Equal("KIND_B", item["kind"]!.GetValue<string>());
        GrpcCodec.Encode(GrpcFixture.ItemType, item.ToJsonString());
    }
}
