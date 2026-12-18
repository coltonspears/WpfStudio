using System.Text.Json.Nodes;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Tests.Grpc.Legacy;
using WpfStudio.Api.Tests.Grpc.Proto;
using Duration = Google.Protobuf.WellKnownTypes.Duration;
using Status = WpfStudio.Api.Tests.Grpc.Proto.Status;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>
/// The JSON codec, checked against the reference implementation: messages built and serialized by Google.Protobuf are
/// decoded and compared with its JSON formatter, and the formatter's JSON is encoded and parsed back by Google.Protobuf.
/// </summary>
public sealed class GrpcCodecTests
{
    private static GrpcMessageType OrderType => GrpcFixture.OrderType;

    /// <summary>Named orders that between them use every field kind and every well-known type.</summary>
    public static TheoryData<string> Samples => new(SampleOrders.Keys);

    private static readonly Dictionary<string, Func<Order>> SampleOrders = new()
    {
        ["empty"] = () => new Order(),
        ["id"] = () => new Order { Id = 42 },
        ["negative id"] = () => new Order { Id = -7 },
        ["largest id"] = () => new Order { Id = long.MaxValue },
        ["smallest id"] = () => new Order { Id = long.MinValue },
        ["unicode name"] = () => new Order { CustomerName = "Zoë “quotes” 日本 🚀" },
        ["lines"] = () => new Order { Lines = { new Line { Sku = "A", Quantity = 1, Price = 2.5 }, new Line { Sku = "B", Quantity = -3 } } },
        ["enum"] = () => new Order { Status = Status.Shipped },
        ["enum number nobody named"] = () => new Order { Status = (Status)9 },
        ["string map"] = () => new Order { Labels = { ["a"] = "1", ["with space"] = "" } },
        ["message map"] = () => new Order { LinesByNumber = { [1] = new Line { Sku = "x" }, [-2] = new Line() } },
        ["bytes"] = () => new Order { Signature = ByteString.CopyFrom(0, 1, 2, 250, 255) },
        ["oneof string"] = () => new Order { Card = "4111" },
        ["oneof int64"] = () => new Order { Voucher = 99 },
        ["oneof message"] = () => new Order { Credit = new Line { Sku = "c" } },
        ["oneof set to its default"] = () => new Order { Card = "" },
        ["proto3 optional at zero"] = () => new Order { Priority = 0 },
        ["packed ints"] = () => new Order { Counts = { 1, -1, int.MaxValue, int.MinValue, 0 } },
        ["zigzag"] = () => new Order { Deltas = { -1, 1, long.MinValue, long.MaxValue }, S32 = int.MinValue },
        ["fixed widths"] = () => new Order { F32 = uint.MaxValue, F64 = ulong.MaxValue, Sf32 = -5, Sf64 = long.MinValue },
        ["unsigned"] = () => new Order { U32 = uint.MaxValue, U64 = ulong.MaxValue },
        ["float and bool"] = () => new Order { Ratio = 1.5f, Urgent = true },
        ["timestamp seconds"] = () => new Order { PlacedAt = new Timestamp { Seconds = 1_766_050_200 } },
        ["timestamp millis"] = () => new Order { PlacedAt = new Timestamp { Seconds = 1, Nanos = 5_000_000 } },
        ["timestamp micros"] = () => new Order { PlacedAt = new Timestamp { Seconds = -1, Nanos = 120_000 } },
        ["timestamp nanos"] = () => new Order { PlacedAt = new Timestamp { Seconds = 253_402_300_799, Nanos = 999_999_999 } },
        ["duration"] = () => new Order { Wait = new Duration { Seconds = 90, Nanos = 250_000_000 } },
        ["negative duration"] = () => new Order { Wait = new Duration { Seconds = -1, Nanos = -500_000_000 } },
        ["wrappers"] = () => new Order { MaybeCount = 0, MaybeNote = "", MaybeFlag = false, MaybeBig = -12, MaybeBytes = ByteString.CopyFromUtf8("hi"), MaybeDouble = 0.25, MaybeU32 = 7, MaybeU64 = ulong.MaxValue, MaybeFloat = -2.5f },
        ["field mask"] = () => new Order { Mask = new FieldMask { Paths = { "customer_name", "lines.sku" } } },
        ["struct"] = () => new Order { Extra = new Struct { Fields = { ["n"] = Value.ForNumber(2.5), ["s"] = Value.ForString("t"), ["b"] = Value.ForBool(true), ["z"] = Value.ForNull(), ["o"] = Value.ForStruct(new Struct { Fields = { ["k"] = Value.ForList(Value.ForNumber(1), Value.ForString("x")) } }) } } },
        ["value"] = () => new Order { AnyValue = Value.ForString("free") },
        ["list"] = () => new Order { List = new ListValue { Values = { Value.ForBool(false), Value.ForNull(), Value.ForNumber(-0.5) } } },
        ["any message"] = () => new Order { Attachment = Any.Pack(new Line { Sku = "packed", Quantity = 3 }) },
        ["any well-known"] = () => new Order { Attachment = Any.Pack(new Timestamp { Seconds = 10 }) },
        ["empty message"] = () => new Order { Nothing = new Empty() },
        ["recursive"] = () => new Order { Parent = new Order { Id = 1, Parent = new Order { CustomerName = "grand" } } },
        ["repeated enums, strings and bytes"] = () => new Order { History = { Status.Open, Status.Unknown, Status.Shipped }, Tags = { "a", "", "c" }, Blobs = { ByteString.Empty, ByteString.CopyFrom(9) } },
        ["special doubles"] = () => new Order { Doubles = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0, -0.0001, 1e300 } },
        ["bool and uint64 map keys"] = () => new Order { Flags = { [true] = "yes", [false] = "no" }, Statuses = { [ulong.MaxValue] = Status.Open, [0] = Status.Unknown } },
        ["nested type"] = () => new Order { Note = new Order.Types.Note { Text = "nested" } },
        ["imported type"] = () => new Order { Total = new Money { Currency = "EUR", Units = 3, Nanos = 500_000_000 } },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void DecodesWhatTheReferenceWritesAsItsFormatterDoes(string sample)
    {
        var order = SampleOrders[sample]();
        var decoded = GrpcCodec.Decode(OrderType, order.ToByteArray(), GrpcFixture.Set);
        var expected = JsonNode.Parse(GrpcFixture.Formatter.Format(order));
        Assert.True(JsonNode.DeepEquals(expected, decoded.Json), $"Expected {expected?.ToJsonString()}\nbut got {decoded.Json?.ToJsonString()}");
        Assert.Equal(0, decoded.UnknownFields);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EncodesTheFormattersJsonIntoBytesTheReferenceReadsBack(string sample)
    {
        var order = SampleOrders[sample]();
        var bytes = GrpcCodec.Encode(OrderType, GrpcFixture.Formatter.Format(order), GrpcFixture.Set);
        Assert.Equal(order, Order.Parser.ParseFrom(bytes));
    }

    private static Order EncodeToOrder(string json) => Order.Parser.ParseFrom(GrpcCodec.Encode(OrderType, json, GrpcFixture.Set));

    [Theory]
    [InlineData("""{"customerName":"Ada"}""")]
    [InlineData("""{"customer_name":"Ada"}""")]
    public void ReadsBothTheJsonNameAndTheProtoName(string json) => Assert.Equal("Ada", EncodeToOrder(json).CustomerName);

    [Theory]
    [InlineData("""{"status":"STATUS_SHIPPED"}""", Status.Shipped)]
    [InlineData("""{"status":2}""", Status.Shipped)]
    [InlineData("""{"status":"1"}""", Status.Open)]
    public void ReadsEnumsByNameOrNumber(string json, Status expected) => Assert.Equal(expected, EncodeToOrder(json).Status);

    [Theory]
    [InlineData("""{"id":"9007199254740993"}""", 9_007_199_254_740_993L)]
    [InlineData("""{"id":12}""", 12L)]
    [InlineData("""{"id":"-3"}""", -3L)]
    [InlineData("""{"id":1e3}""", 1000L)]
    [InlineData("""{"id":"2.0"}""", 2L)]
    public void ReadsSixtyFourBitIntegersAsStringsOrNumbers(string json, long expected) => Assert.Equal(expected, EncodeToOrder(json).Id);

    [Theory]
    [InlineData("""{"signature":"AAH6/w=="}""")]
    [InlineData("""{"signature":"AAH6_w"}""")]
    public void ReadsStandardAndUrlSafeBase64(string json) => Assert.Equal(new byte[] { 0, 1, 250, 255 }, EncodeToOrder(json).Signature.ToByteArray());

    [Theory]
    [InlineData("""{"ratio":"NaN"}""")]
    [InlineData("""{"ratio":"Infinity"}""")]
    [InlineData("""{"ratio":"-Infinity"}""")]
    public void ReadsTheSpecialFloatValues(string json) => Assert.False(float.IsFinite(EncodeToOrder(json).Ratio));

    [Fact]
    public void NullLeavesAFieldUnsetButIsANullValueInAValueField()
    {
        var order = EncodeToOrder("""{"customerName":null,"parent":null,"anyValue":null}""");
        Assert.Equal("", order.CustomerName);
        Assert.Null(order.Parent);
        Assert.Equal(Value.KindOneofCase.NullValue, order.AnyValue.KindCase);
    }

    [Fact]
    public void EmptyTextIsTheEmptyMessage() => Assert.Empty(GrpcCodec.Encode(OrderType, "  "));

    [Fact]
    public void CommentsAndTrailingCommasAreAllowedInTheMessage() => Assert.Equal(5, EncodeToOrder("{ // the order\n \"id\": 5, }").Id);

    [Theory]
    [InlineData("""{"lines":[{"sku":"a"},{"sku":"b"},{"quantity":"many"}]}""", "lines[2].quantity")]
    [InlineData("""{"parent":{"parent":{"id":"x"}}}""", "parent.parent.id")]
    [InlineData("""{"labels":{"k":5}}""", "labels[\"k\"]")]
    [InlineData("""{"linesByNumber":{"one":{}}}""", "linesByNumber[\"one\"]")]
    [InlineData("""{"status":"STATUS_LOST"}""", "status")]
    [InlineData("""{"counts":[1,null]}""", "counts[1]")]
    [InlineData("""{"u32":-1}""", "u32")]
    [InlineData("""{"priority":3000000000}""", "priority")]
    [InlineData("""{"urgent":"yes"}""", "urgent")]
    [InlineData("""{"signature":"not base64!"}""", "signature")]
    [InlineData("""{"placedAt":"yesterday"}""", "placedAt")]
    [InlineData("""{"wait":"5 minutes"}""", "wait")]
    [InlineData("""{"lines":{"sku":"a"}}""", "lines")]
    [InlineData("""{"nmae":"typo"}""", "nmae")]
    [InlineData("""{"ratio":1e39}""", "ratio")]
    [InlineData("""{"flags":{"maybe":"x"}}""", "flags[\"maybe\"]")]
    [InlineData("""{"attachment":{"@type":"type.googleapis.com/nowhere.Thing","a":1}}""", "attachment")]
    public void AWrongValueNamesTheFieldsPath(string json, string path)
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(OrderType, json, GrpcFixture.Set));
        Assert.Equal(path, exception.Path);
        Assert.StartsWith(path + " ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownFieldNameListsTheFieldsThereAre()
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(OrderType, """{"nmae":"typo"}"""));
        Assert.Contains("customerName", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoMembersOfOneOneofIsAnErrorThatNamesBoth()
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(OrderType, """{"card":"4111","voucher":"5"}"""));
        Assert.Contains("card", exception.Message, StringComparison.Ordinal);
        Assert.Contains("voucher", exception.Message, StringComparison.Ordinal);
        Assert.Contains("payment", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BothSpellingsOfOneFieldIsAnError() =>
        Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(OrderType, """{"customerName":"a","customer_name":"b"}"""));

    [Fact]
    public void InvalidJsonIsReportedAsSuch()
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(OrderType, "{\"id\": "));
        Assert.Contains("not valid JSON", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnyOfATypeNobodyDescribesTravelsAsItsBase64Bytes()
    {
        var order = EncodeToOrder("""{"attachment":{"@type":"type.googleapis.com/elsewhere.Thing","value":"CgF4"}}""");
        Assert.Equal("type.googleapis.com/elsewhere.Thing", order.Attachment.TypeUrl);
        Assert.Equal(new byte[] { 10, 1, 120 }, order.Attachment.Value.ToByteArray());
        var back = GrpcCodec.Decode(OrderType, order.ToByteArray(), GrpcFixture.Set).Json!;
        Assert.Equal("CgF4", back["attachment"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void UnknownFieldsInAReplyAreLeftOutButCounted()
    {
        var bytes = new Order { Id = 3 }.ToByteArray().Concat(UnknownField(99, 1)).Concat(UnknownField(100, 2)).ToArray();
        var nested = new Order { Parent = new Order { Id = 1 } }.ToByteArray();
        var decoded = GrpcCodec.Decode(OrderType, bytes, GrpcFixture.Set);
        Assert.Equal(2, decoded.UnknownFields);
        Assert.Equal("""{"id":"3"}""", decoded.Json!.ToJsonString());
        Assert.Equal(0, GrpcCodec.Decode(OrderType, nested).UnknownFields);

        static byte[] UnknownField(int number, int value)
        {
            using var stream = new MemoryStream();
            var output = new CodedOutputStream(stream);
            output.WriteTag(number, WireFormat.WireType.Varint);
            output.WriteInt32(value);
            output.Flush();
            return stream.ToArray();
        }
    }

    [Fact]
    public void PackedAndUnpackedRepeatedScalarsAreBothRead()
    {
        // Field 12 (counts) written once packed and twice unpacked: all values are kept, in order.
        byte[] bytes = [0x62, 0x02, 0x01, 0x02, 0x60, 0x03, 0x60, 0x04];
        var json = GrpcCodec.Decode(OrderType, bytes).Json!;
        Assert.Equal("[1,2,3,4]", json["counts"]!.ToJsonString());
        Assert.Equal(new[] { 1, 2, 3, 4 }, Order.Parser.ParseFrom(bytes).Counts);
    }

    [Fact]
    public void AMessageFieldSentTwiceIsMergedAndALaterScalarWins()
    {
        var bytes = new Order { Parent = new Order { Id = 1 }, CustomerName = "a" }.ToByteArray()
            .Concat(new Order { Parent = new Order { CustomerName = "p" }, CustomerName = "b" }.ToByteArray()).ToArray();
        var expected = JsonNode.Parse(GrpcFixture.Formatter.Format(Order.Parser.ParseFrom(bytes)));
        Assert.True(JsonNode.DeepEquals(expected, GrpcCodec.Decode(OrderType, bytes).Json));
    }

    [Fact]
    public void ALaterOneofMemberReplacesAnEarlierOne()
    {
        var bytes = new Order { Card = "x" }.ToByteArray().Concat(new Order { Voucher = 4 }.ToByteArray()).ToArray();
        Assert.Equal("""{"voucher":"4"}""", GrpcCodec.Decode(OrderType, bytes).Json!.ToJsonString());
    }

    [Fact]
    public void BytesThatAreNotProtobufAreReported()
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Decode(OrderType, new byte[] { 0x0A, 0x09, 0x41 }));
        Assert.Contains("not valid protobuf", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultsCanBeWrittenOut()
    {
        var json = GrpcCodec.Decode(OrderType, new Order().ToByteArray(), emitDefaults: true).Json!;
        Assert.Equal("0", json["id"]!.GetValue<string>());
        Assert.Equal("STATUS_UNKNOWN", json["status"]!.GetValue<string>());
        Assert.Equal("[]", json["lines"]!.ToJsonString());
        Assert.Null(json["parent"]);
    }

    // ---------------------------------------------------------------- proto2

    [Fact]
    public void Proto2RequiredFieldsAreRequired()
    {
        var exception = Assert.Throws<GrpcCodecException>(() => GrpcCodec.Encode(GrpcFixture.ItemType, """{"count":1}"""));
        Assert.Equal("name", exception.Path);
    }

    [Fact]
    public void Proto2FieldsKeepPresenceAndDefaultsApplyWhenAbsent()
    {
        var bytes = GrpcCodec.Encode(GrpcFixture.ItemType, """{"name":"n","count":0}""");
        var item = Item.Parser.ParseFrom(bytes);
        Assert.True(item.HasCount);
        Assert.Equal(0, item.Count);
        Assert.False(item.HasColour);
        Assert.Equal("blue", item.Colour);
        Assert.Equal(Item.Types.Kind.B, item.Kind);
        Assert.Equal("""{"name":"n","count":0}""", GrpcCodec.Decode(GrpcFixture.ItemType, bytes).Json!.ToJsonString());
    }

    [Fact]
    public void Proto2PackedAndUnpackedRepeatedFieldsAreWrittenAsDeclared()
    {
        var item = new Item { Name = "n", PackedValues = { 1, 2 }, Values = { 3, 4 }, Kind = Item.Types.Kind.A };
        var json = GrpcFixture.Formatter.Format(item);
        var bytes = GrpcCodec.Encode(GrpcFixture.ItemType, json);
        Assert.Equal(item.ToByteArray(), bytes);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), GrpcCodec.Decode(GrpcFixture.ItemType, item.ToByteArray()).Json));
    }
}
