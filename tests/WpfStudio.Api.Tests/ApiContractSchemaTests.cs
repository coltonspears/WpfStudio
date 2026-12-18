using WpfStudio.Api.Contract;
using static WpfStudio.Api.Tests.ApiContractSamples;

namespace WpfStudio.Api.Tests;

/// <summary>Each schema keyword the contract check reads, with a value that fits it and one that does not.</summary>
public sealed class ApiContractSchemaTests
{
    [Theory]
    [InlineData("""{"type":"integer"}""", "5", null)]
    [InlineData("""{"type":"integer"}""", "5.0", null)]
    [InlineData("""{"type":"integer"}""", "5.5", "type")]
    [InlineData("""{"type":"integer"}""", "\"5\"", "type")]
    [InlineData("""{"type":"number"}""", "5.5", null)]
    [InlineData("""{"type":"string"}""", "true", "type")]
    [InlineData("""{"type":"boolean"}""", "false", null)]
    [InlineData("""{"type":"object"}""", "[]", "type")]
    [InlineData("""{"type":"array"}""", "[]", null)]
    [InlineData("""{"type":["string","integer"]}""", "3", null)]
    [InlineData("""{"type":["string","integer"]}""", "{}", "type")]
    [InlineData("""{"enum":["cat","dog"]}""", "\"dog\"", null)]
    [InlineData("""{"enum":["cat","dog"]}""", "\"cow\"", "enum")]
    [InlineData("""{"enum":[1,2]}""", "2.0", null)]
    [InlineData("""{"const":{"a":1}}""", """{"a":1.0}""", null)]
    [InlineData("""{"const":"on"}""", "\"off\"", "const")]
    [InlineData("""{"type":"string","format":"date-time"}""", "\"2026-12-17T10:30:00Z\"", null)]
    [InlineData("""{"type":"string","format":"date-time"}""", "\"2026-12-17T10:30:00.123+01:00\"", null)]
    [InlineData("""{"type":"string","format":"date-time"}""", "\"2026-12-17 10:30\"", "format")]
    [InlineData("""{"type":"string","format":"date-time"}""", "\"2026-13-40T10:30:00Z\"", "format")]
    [InlineData("""{"type":"string","format":"date"}""", "\"2026-02-28\"", null)]
    [InlineData("""{"type":"string","format":"date"}""", "\"2026-02-30\"", "format")]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"0f8fad5b-d9cb-469f-a165-70867728950e\"", null)]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"0f8fad5bd9cb469fa16570867728950e\"", "format")]
    [InlineData("""{"type":"string","format":"email"}""", "\"ann@example.com\"", null)]
    [InlineData("""{"type":"string","format":"email"}""", "\"ann at example.com\"", "format")]
    [InlineData("""{"type":"string","format":"uri"}""", "\"https://example.com/a?b=c\"", null)]
    [InlineData("""{"type":"string","format":"uri"}""", "\"/a/b\"", "format")]
    [InlineData("""{"type":"string","format":"made-up"}""", "\"anything\"", null)]
    [InlineData("""{"type":"integer","format":"int32"}""", "2147483647", null)]
    [InlineData("""{"type":"integer","format":"int32"}""", "2147483648", "format")]
    [InlineData("""{"type":"integer","format":"int64"}""", "9223372036854775807", null)]
    [InlineData("""{"type":"integer","format":"int64"}""", "9223372036854775808", "format")]
    [InlineData("""{"type":"number","format":"float"}""", "1.5", null)]
    [InlineData("""{"type":"number","format":"float"}""", "1e39", "format")]
    [InlineData("""{"type":"number","format":"double"}""", "1e300", null)]
    [InlineData("""{"type":"string","minLength":2}""", "\"ab\"", null)]
    [InlineData("""{"type":"string","minLength":2}""", "\"a\"", "minLength")]
    [InlineData("""{"type":"string","maxLength":2}""", "\"😀😀\"", null)]
    [InlineData("""{"type":"string","maxLength":2}""", "\"abc\"", "maxLength")]
    [InlineData("""{"type":"string","pattern":"^[A-Z]{3}$"}""", "\"ABC\"", null)]
    [InlineData("""{"type":"string","pattern":"^[A-Z]{3}$"}""", "\"abc\"", "pattern")]
    [InlineData("""{"type":"number","minimum":1}""", "1", null)]
    [InlineData("""{"type":"number","minimum":1}""", "0.5", "minimum")]
    [InlineData("""{"type":"number","maximum":10}""", "10", null)]
    [InlineData("""{"type":"number","maximum":10}""", "10.01", "maximum")]
    [InlineData("""{"type":"number","exclusiveMinimum":1}""", "1", "exclusiveMinimum")]
    [InlineData("""{"type":"number","exclusiveMinimum":1}""", "1.1", null)]
    [InlineData("""{"type":"number","exclusiveMaximum":10}""", "10", "exclusiveMaximum")]
    [InlineData("""{"type":"array","minItems":1}""", "[1]", null)]
    [InlineData("""{"type":"array","minItems":1}""", "[]", "minItems")]
    [InlineData("""{"type":"array","maxItems":1}""", "[1,2]", "maxItems")]
    [InlineData("""{"type":"array","uniqueItems":true}""", """[1,"1",{"a":1}]""", null)]
    [InlineData("""{"type":"array","uniqueItems":true}""", """[{"a":1,"b":2},{"b":2,"a":1.0}]""", "uniqueItems")]
    [InlineData("""{"type":"array","items":{"type":"integer"}}""", "[1,2,3]", null)]
    [InlineData("""{"type":"array","items":{"type":"integer"}}""", "[1,\"2\",3]", "type")]
    [InlineData("""{"type":"object","required":["id"]}""", """{"id":1}""", null)]
    [InlineData("""{"type":"object","required":["id"]}""", """{"name":"a"}""", "required")]
    [InlineData("""{"type":"object","properties":{"id":{"type":"integer"}},"additionalProperties":false}""", """{"id":1}""", null)]
    [InlineData("""{"type":"object","properties":{"id":{"type":"integer"}},"additionalProperties":false}""", """{"id":1,"extra":2}""", "additionalProperties")]
    [InlineData("""{"type":"object","additionalProperties":{"type":"integer"}}""", """{"a":1,"b":2}""", null)]
    [InlineData("""{"type":"object","additionalProperties":{"type":"integer"}}""", """{"a":1,"b":"two"}""", "type")]
    [InlineData("""{"allOf":[{"required":["a"]},{"required":["b"]}]}""", """{"a":1,"b":2}""", null)]
    [InlineData("""{"allOf":[{"required":["a"]},{"required":["b"]}]}""", """{"a":1}""", "required")]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"integer"}]}""", "3", null)]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"integer"}]}""", "true", "anyOf")]
    [InlineData("""{"oneOf":[{"type":"string"},{"type":"integer"}]}""", "\"a\"", null)]
    [InlineData("""{"oneOf":[{"type":"number"},{"type":"integer"}]}""", "3", "oneOf")]
    [InlineData("""{"oneOf":[{"type":"string"},{"type":"integer"}]}""", "[]", "oneOf")]
    [InlineData("true", "\"anything\"", null)]
    [InlineData("""{"type":"object","properties":{"never":false}}""", """{"never":1}""", "false")]
    public void EachKeywordPassesAFittingValueAndReportsAWrongOne(string schema, string body, string? rule)
    {
        var findings = Check(schema, body);
        if (rule is null) Assert.Empty(findings);
        else Assert.Equal(rule, Assert.Single(findings).Rule);
    }

    [Fact]
    public void AFindingSaysWhereWhatWasExpectedAndWhatCame()
    {
        var finding = Assert.Single(Check("""{"type":"object","properties":{"pets":{"type":"array","items":{"type":"object","properties":{"a/b":{"type":"integer","maximum":3}}}}}}""",
            """{"pets":[{"a/b":1},{"a/b":7}]}"""));
        Assert.Equal("/pets/1/a~1b", finding.Path);
        Assert.Equal("maximum", finding.Rule);
        Assert.Equal("at most 3", finding.Expected);
        Assert.Equal("7", finding.Actual);
        Assert.Equal(ApiContractSeverity.Error, finding.Severity);
    }

    [Fact]
    public void OpenApi30BoundsAreFlagsBesideTheBound()
    {
        const string schema = """{"type":"number","minimum":0,"exclusiveMinimum":true,"maximum":5,"exclusiveMaximum":false}""";
        Assert.Equal("exclusiveMinimum", Assert.Single(Check(schema, "0", "3.0.3")).Rule);
        Assert.Empty(Check(schema, "5", "3.0.3"));
        Assert.Equal("maximum", Assert.Single(Check(schema, "5.5", "3.0.3")).Rule);
    }

    [Fact]
    public void NullIsNullableIn30AndATypeIn31()
    {
        const string nullable = """{"type":"string","nullable":true}""";
        Assert.Empty(Check(nullable, "null", "3.0.3"));
        // 3.1 has no nullable: the keyword is ignored and null is not a string.
        Assert.Equal("type", Assert.Single(Check(nullable, "null", "3.1.0")).Rule);

        var notNullable = Assert.Single(Check("""{"type":"string"}""", "null", "3.0.3"));
        Assert.Contains("nullable", notNullable.Actual, StringComparison.Ordinal);

        Assert.Empty(Check("""{"type":["string","null"]}""", "null", "3.1.0"));
        Assert.Empty(Check("""{"type":"null"}""", "null", "3.1.0"));

        // Descriptions often put nullable beside a $ref in 3.0, where the other keywords are otherwise ignored.
        const string components = """{"Name":{"type":"string"}}""";
        Assert.Empty(Check("""{"$ref":"#/components/schemas/Name","nullable":true}""", "null", "3.0.3", components));
    }

    [Fact]
    public void AnUnquotedNullInAYamlTypeListIsTheNullType()
    {
        var document = ApiContractDocument.Parse("""
            openapi: 3.1.0
            info: { title: t, version: "1" }
            paths:
              /x:
                get:
                  responses:
                    "200":
                      description: ok
                      content:
                        application/json:
                          schema:
                            type: [integer, null]
            """, "t.yaml");
        Assert.Empty(Check(document, "null"));
        Assert.Empty(Check(document, "4"));
        Assert.Equal("type", Assert.Single(Check(document, "\"4\"")).Rule);
    }

    [Fact]
    public void KeywordsBesideARefCountIn31Only()
    {
        const string components = """{"Name":{"type":"string"}}""";
        const string schema = """{"$ref":"#/components/schemas/Name","maxLength":2}""";
        Assert.Empty(Check(schema, "\"long\"", "3.0.3", components));
        Assert.Equal("maxLength", Assert.Single(Check(schema, "\"long\"", "3.1.0", components)).Rule);
    }

    [Fact]
    public void ARequiredWriteOnlyPropertyNeedNotBeReturnedAndIsAWarningWhenItIs()
    {
        const string schema = """{"type":"object","required":["name","secretAnswer"],"properties":{"name":{"type":"string"},"secretAnswer":{"type":"string","writeOnly":true}}}""";
        Assert.Empty(Check(schema, """{"name":"a"}"""));
        var finding = Assert.Single(Check(schema, """{"name":"a","secretAnswer":"b"}"""));
        Assert.Equal(("/secretAnswer", "writeOnly", ApiContractSeverity.Warning), (finding.Path, finding.Rule, finding.Severity));
        // A read-only property is what a response is for.
        Assert.Empty(Check("""{"type":"object","required":["id"],"properties":{"id":{"type":"integer","readOnly":true}}}""", """{"id":1}"""));
    }

    [Fact]
    public void TheDiscriminatorPicksTheSchemaByItsMappingOrByName()
    {
        var document = OrdersDocument();
        var payment = document.OperationList.Single(operation => operation.Info.OperationId == "getPayment");
        IReadOnlyList<ApiContractFinding> Payment(string body) => new ApiContractChecker(document).Check(payment, "GET", Json(body)).Findings;

        Assert.Empty(Payment("""{"method":"card","last4":"4242"}"""));
        Assert.Empty(Payment("""{"method":"transfer","account":"NL00BANK0123"}"""));
        // The mapping picked Card, so only Card's rules are reported, not a vague "none of the schemas fits".
        var wrong = Assert.Single(Payment("""{"method":"card","last4":"42"}"""));
        Assert.Equal(("/last4", "pattern"), (wrong.Path, wrong.Rule));
        // "transfer" maps to a bare schema name.
        Assert.Equal("minLength", Assert.Single(Payment("""{"method":"transfer","account":"short"}""")).Rule);
        var unknown = Assert.Single(Payment("""{"method":"cash"}"""));
        Assert.Equal(("/method", "discriminator"), (unknown.Path, unknown.Rule));
        Assert.Contains("card", unknown.Expected, StringComparison.Ordinal);
        Assert.Equal("missing", Assert.Single(Payment("""{"last4":"4242"}""")).Actual);

        // Without a mapping, the value names a schema the branches refer to.
        const string components = """{"Cat":{"type":"object","required":["meows"]},"Dog":{"type":"object","required":["barks"]}}""";
        const string schema = """{"oneOf":[{"$ref":"#/components/schemas/Cat"},{"$ref":"#/components/schemas/Dog"}],"discriminator":{"propertyName":"kind"}}""";
        Assert.Empty(Check(schema, """{"kind":"Dog","barks":true}""", "3.1.0", components));
        Assert.Equal("required", Assert.Single(Check(schema, """{"kind":"Dog","meows":true}""", "3.1.0", components)).Rule);
    }

    [Fact]
    public void AOneOfThatFitsNoBranchSaysWhyTheClosestFailed()
    {
        var finding = Assert.Single(Check("""{"oneOf":[{"type":"object","required":["a","b"]},{"type":"object","required":["a"],"properties":{"a":{"type":"integer"}}}]}""", """{"a":"x"}"""));
        Assert.Equal("oneOf", finding.Rule);
        Assert.Contains("closest", finding.Actual, StringComparison.Ordinal);
    }

    [Fact]
    public void APatternThatRunsTooLongIsAWarningAndABrokenOneIsReported()
    {
        var slow = Assert.Single(Check("""{"type":"string","pattern":"^(a+)+$"}""", "\"" + new string('a', 40) + "!\""));
        Assert.Equal(("pattern", ApiContractSeverity.Warning), (slow.Rule, slow.Severity));
        Assert.Contains("longer than", slow.Actual, StringComparison.Ordinal);

        var broken = Assert.Single(Check("""{"type":"string","pattern":"([a-z"}""", "\"abc\""));
        Assert.Equal(("pattern", ApiContractSeverity.Warning), (broken.Rule, broken.Severity));
    }

    [Fact]
    public void FindingsAreCappedAndTheRestCounted()
    {
        var document = WithSchema("""{"type":"array","items":{"type":"integer"}}""");
        var body = "[" + string.Join(',', Enumerable.Repeat("\"x\"", 300)) + "]";
        var sink = new ApiContractChecker(document).Check(document.OperationList[0], "GET", Json(body), maxFindings: 5);
        Assert.Equal(5, sink.Findings.Count);
        Assert.Equal(295, sink.Omitted);
        Assert.Equal(300, sink.Errors);
    }

    [Fact]
    public void ASchemaThatRefersToItselfChecksNestedValuesAndStopsOnAnEndlessLoop()
    {
        const string components = """{"Node":{"type":"object","properties":{"value":{"type":"integer"},"next":{"$ref":"#/components/schemas/Node"}}},"A":{"$ref":"#/components/schemas/B"},"B":{"$ref":"#/components/schemas/A"}}""";
        var finding = Assert.Single(Check("""{"$ref":"#/components/schemas/Node"}""", """{"value":1,"next":{"value":2,"next":{"value":"three"}}}""", "3.1.0", components));
        Assert.Equal("/next/next/value", finding.Path);

        var loop = Assert.Single(Check("""{"$ref":"#/components/schemas/A"}""", "1", "3.1.0", components));
        Assert.Equal(("$ref", ApiContractSeverity.Warning), (loop.Rule, loop.Severity));
    }
}
