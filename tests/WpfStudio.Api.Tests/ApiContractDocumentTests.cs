using System.Text.Json;
using WpfStudio.Api.Contract;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using static WpfStudio.Api.Tests.ApiContractSamples;

namespace WpfStudio.Api.Tests;

/// <summary>Reading descriptions and their references, matching requests to operations, and the checks on a response beyond its body.</summary>
public sealed class ApiContractDocumentTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfstudio-api-contract-" + Guid.NewGuid().ToString("N"));

    public ApiContractDocumentTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Description(string schema) =>
        """{"openapi":"3.1.0","info":{"title":"t","version":"1"},"paths":{"/x":{"get":{"responses":{"200":{"description":"ok","content":{"application/json":{"schema":"""
        + schema + "}}}}}}}}";

    // ------------------------------------------------------------------ reading

    [Fact]
    public void BothSamplesAreReadWithTheirOperationsAndServers()
    {
        var pets = PetShopDocument();
        Assert.Equal("OpenAPI 3.1.0", pets.Version);
        Assert.True(pets.Is31);
        Assert.Equal(7, pets.Operations.Count);
        Assert.Contains(pets.Operations, operation => operation is { Method: "GET", Path: "/pets/{petId}/photo", Deprecated: true });
        Assert.Equal(["https://pets.example.test/v1"], pets.Servers);
        Assert.Empty(pets.Problems);

        var orders = OrdersDocument();
        Assert.False(orders.Is31);
        Assert.Equal(["/api"], orders.Servers);
    }

    [Theory]
    [InlineData("""{"swagger":"2.0","info":{}}""", "Swagger 2.0")]
    [InlineData("""{"openapi":"4.0.0"}""", "OpenAPI 4.0.0")]
    [InlineData("""{"info":{}}""", "no 'openapi'")]
    [InlineData("[1,2]", "not an object")]
    public void WhatIsNotAnOpenApi3DescriptionIsRefusedWithASentence(string text, string expected)
    {
        var error = Assert.Throws<FormatException>(() => ApiContractDocument.Parse(text, "x.json"));
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReferencesAreFollowedIntoFilesNextToTheDescription()
    {
        Write("schemas/pet.yaml", """
            Pet:
              type: object
              required: [name]
              properties:
                name: { type: string }
                owner: { $ref: "owner.json#/Owner" }
            """);
        Write("schemas/owner.json", """{"Owner":{"type":"object","required":["id"],"properties":{"id":{"type":"integer"}}}}""");
        var document = ApiContractDocument.Load(Write("api.json", Description("""{"$ref":"schemas/pet.yaml#/Pet"}""")));
        Assert.Empty(document.Problems);

        Assert.Empty(Check(document, """{"name":"Rex","owner":{"id":4}}"""));
        // The owner's file is read against the folder of the pet's file, where the reference was written.
        var finding = Assert.Single(Check(document, """{"name":"Rex","owner":{"id":"four"}}"""));
        Assert.Equal(("/owner/id", "type"), (finding.Path, finding.Rule));
    }

    [Fact]
    public void FilesThatReferToEachOtherAreReadOnceAndTheirSchemasStillChecked()
    {
        Write("a.json", """{"A":{"type":"object","properties":{"b":{"$ref":"b.json#/B"}}}}""");
        Write("b.json", """{"B":{"type":"object","properties":{"a":{"$ref":"a.json#/A"},"n":{"type":"integer"}}}}""");
        var document = ApiContractDocument.Load(Write("api.json", Description("""{"$ref":"a.json#/A"}""")));
        Assert.Empty(document.Problems);
        var finding = Assert.Single(Check(document, """{"b":{"a":{"b":{"n":"x"}}}}"""));
        Assert.Equal("/b/a/b/n", finding.Path);
    }

    [Fact]
    public void ReferencesThatLeadTooManyFilesDeepAreStopped()
    {
        for (var i = 0; i <= ApiContractDocument.MaxFileDepth + 2; i++)
            Write($"f{i}.json", """{"S":{"type":"object","properties":{"next":{"$ref":"f""" + (i + 1) + """.json#/S"}}}}""");
        var document = ApiContractDocument.Load(Write("api.json", Description("""{"$ref":"f0.json#/S"}""")));
        Assert.Contains(document.Problems, problem => problem.Contains("files deep", StringComparison.Ordinal));
        // What could be read is still checked; the reference past the cap is a warning where a value reaches it.
        var nested = "{}";
        for (var i = 0; i < ApiContractDocument.MaxFileDepth + 1; i++) nested = """{"next":""" + nested + "}";
        var finding = Assert.Single(Check(document, nested));
        Assert.Equal(("$ref", ApiContractSeverity.Warning), (finding.Rule, finding.Severity));
    }

    [Theory]
    [InlineData("https://example.com/schemas.json#/Pet", "network")]
    [InlineData("//example.com/schemas.json#/Pet", "network")]
    [InlineData("file:///etc/schemas.json#/Pet", "network")]
    [InlineData("../outside.json#/Pet", "outside the description's folder")]
    [InlineData("missing.json#/Pet", "does not exist")]
    [InlineData("#Pet", "anchor")]
    [InlineData("#/components/schemas/Nothing", "names nothing")]
    public void AReferenceThatIsNotFollowedSaysWhyAndTheRestIsChecked(string reference, string why)
    {
        Write("outside.json", """{"Pet":{"type":"integer"}}""");
        var document = ApiContractDocument.Load(Write("main/api.json", Description("""{"type":"object","properties":{"pet":{"$ref":""" + JsonSerializer.Serialize(reference) + """},"n":{"type":"integer"}}}""")));
        var findings = Check(document, """{"pet":1,"n":"x"}""");
        Assert.Equal(2, findings.Count);
        var skipped = Assert.Single(findings, finding => finding.Rule == "$ref");
        Assert.Equal(("/pet", ApiContractSeverity.Warning), (skipped.Path, skipped.Severity));
        Assert.Contains(why, skipped.Actual, StringComparison.Ordinal);
        Assert.Single(findings, finding => finding.Rule == "type");
    }

    [Fact]
    public void AnAbsolutePathIsNotFollowed()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "wpfstudio-api-contract-elsewhere.json");
        var document = ApiContractDocument.Load(Write("api.json", Description("""{"$ref":""" + JsonSerializer.Serialize(elsewhere.Replace('\\', '/') + "#/Pet") + "}")));
        Assert.Contains(document.Problems, problem => problem.Contains("not followed", StringComparison.Ordinal));
    }

    [Fact]
    public void ADescriptionKeptAsTextCannotFollowFileReferencesAndSaysSo()
    {
        var document = ApiContractDocument.Parse(Description("""{"$ref":"pet.json#/Pet"}"""), "copy");
        Assert.Contains(document.Problems, problem => problem.Contains("not read from a file", StringComparison.Ordinal));
        Assert.Equal("$ref", Assert.Single(Check(document, "{}")).Rule);
    }

    [Fact]
    public void ARefChainThatLoopsIsCutAtItsCap()
    {
        var document = ApiContractDocument.Parse("""
            {"openapi":"3.0.3","info":{"title":"t","version":"1"},
             "paths":{"/x":{"get":{"responses":{"$ref":"#/components/x-responses/A"}}}},
             "components":{"x-responses":{"A":{"$ref":"#/components/x-responses/B"},"B":{"$ref":"#/components/x-responses/A"}}}}
            """, "loop.json");
        var finding = Assert.Single(new ApiContractChecker(document).Check(document.OperationList[0], "GET", Json("{}")).Findings);
        Assert.Contains("taken for a loop", finding.Actual, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ matching

    private static (string? OperationId, string Path) Match(ApiContractDocument document, string method, string url, IEnumerable<KeyValue>? environment = null, params KeyValue[] pathParameters)
    {
        var request = new ApiRequest { Method = method, Url = url, PathParameters = [.. pathParameters] };
        var (operation, path) = new ApiContractMatcher(document).Match(request, new VariableResolver(null, environment));
        return (operation?.Info.OperationId, path);
    }

    [Theory]
    [InlineData("GET", "https://pets.example.test/v1/pets", "listPets")]
    [InlineData("get", "https://pets.example.test/v1/pets/", "listPets")]
    [InlineData("GET", "https://pets.example.test/v1/pets?limit=5#top", "listPets")]
    [InlineData("POST", "https://pets.example.test/v1/pets", "addPet")]
    [InlineData("GET", "https://pets.example.test/v1/pets/mine", "myPets")]
    [InlineData("GET", "https://pets.example.test/v1/pets/42", "getPet")]
    [InlineData("GET", "https://pets.example.test/v1/pets/my%20cat", "getPet")]
    [InlineData("DELETE", "https://pets.example.test/v1/pets/42", "deletePet")]
    [InlineData("GET", "https://pets.example.test/v1/pets/{petId}", "getPet")]
    [InlineData("GET", "https://pets.example.test/v1/pets/:petId", "getPet")]
    [InlineData("GET", "https://pets.example.test/v1/pets/{{id}}", "getPet")]
    [InlineData("GET", "http://localhost:5000/v1/pets/42/photo", "petPhoto")]
    [InlineData("GET", "http://localhost:5000/pets", "listPets")]
    [InlineData("GET", "/v1/stores/7/inventory", "inventory")]
    [InlineData("PUT", "https://pets.example.test/v1/pets/42", null)]
    [InlineData("GET", "https://pets.example.test/v1/owners", null)]
    [InlineData("GET", "https://pets.example.test/v1/pets/42/photo/large", null)]
    public void ARequestIsMatchedByMethodAndPathTemplate(string method, string url, string? operationId)
    {
        Assert.Equal(operationId, Match(PetShopDocument(), method, url).OperationId);
    }

    [Fact]
    public void ALiteralSegmentWinsOverAParameterWhicheverIsListedFirst()
    {
        var document = ApiContractDocument.Parse("""
            {"openapi":"3.1.0","info":{"title":"t","version":"1"},"paths":{
              "/users/{id}/{part}":{"get":{"operationId":"any","responses":{"200":{"description":"ok"}}}},
              "/users/{id}/avatar":{"get":{"operationId":"avatar","responses":{"200":{"description":"ok"}}}},
              "/users/me/{part}":{"get":{"operationId":"mine","responses":{"200":{"description":"ok"}}}},
              "/files/{name}.json":{"get":{"operationId":"json","responses":{"200":{"description":"ok"}}}},
              "/files/{name}":{"get":{"operationId":"file","responses":{"200":{"description":"ok"}}}}}}
            """, "users.json");
        Assert.Equal("avatar", Match(document, "GET", "/users/5/avatar").OperationId);
        Assert.Equal("any", Match(document, "GET", "/users/5/settings").OperationId);
        // The literal further left decides.
        Assert.Equal("mine", Match(document, "GET", "/users/me/avatar").OperationId);
        Assert.Equal("json", Match(document, "GET", "/files/report.json").OperationId);
        Assert.Equal("file", Match(document, "GET", "/files/report.txt").OperationId);
    }

    [Fact]
    public void TheBaseUrlVariableIsResolvedFromTheEnvironmentOrTakenOff()
    {
        var pets = PetShopDocument();
        Assert.Equal("listPets", Match(pets, "GET", "{{baseUrl}}/pets", [new KeyValue("baseUrl", "https://pets.example.test/v1")]).OperationId);
        Assert.Equal("listPets", Match(pets, "GET", "{{baseUrl}}/pets", [new KeyValue("baseUrl", "http://localhost:8080/v1/")]).OperationId);
        // Unresolved, the variable stands for the server: what follows it is the path.
        Assert.Equal("listPets", Match(pets, "GET", "{{baseUrl}}/pets").OperationId);
        Assert.Equal("getPet", Match(pets, "GET", "{{baseUrl}}/pets/{{petId}}").OperationId);

        // A server given only as a path, as in the order service.
        var orders = OrdersDocument();
        Assert.Equal("getOrder", Match(orders, "GET", "{{host}}/api/orders/17", [new KeyValue("host", "https://shop.example.test")]).OperationId);
        Assert.Equal("getOrder", Match(orders, "GET", "https://shop.example.test/orders/17").OperationId);
    }

    [Fact]
    public void PathParametersWithValuesAreFilledInBeforeMatching()
    {
        var pets = PetShopDocument();
        Assert.Equal("myPets", Match(pets, "GET", "/v1/pets/:which", null, new KeyValue("which", "mine")).OperationId);
        Assert.Equal("getPet", Match(pets, "GET", "/v1/pets/:which", null, new KeyValue("which", "")).OperationId);
        Assert.Equal("myPets", Match(pets, "GET", "/v1/pets/{which}", [new KeyValue("who", "mine")], new KeyValue("which", "{{who}}")).OperationId);
    }

    // ------------------------------------------------------------------ status, content type, headers

    private static IReadOnlyList<ApiContractFinding> Respond(string operationId, ApiContractResponse response, string method = "GET")
    {
        var document = PetShopDocument();
        return new ApiContractChecker(document).Check(document.OperationList.Single(operation => operation.Info.OperationId == operationId), method, response).Findings;
    }

    private const string Rex = """{"id":1,"name":"Rex","kind":"dog"}""";

    [Fact]
    public void ACompliantResponsePasses()
    {
        Assert.Empty(Respond("listPets", Json($"[{Rex}]", 200, ("X-Total-Count", "1"))));
        Assert.Empty(Respond("getPet", Json(Rex)));
        Assert.Empty(Respond("getPet", Json("""{"id":1,"name":"Rex","kind":"dog","tag":null,"born":"2020-05-01","code":"ABC-123"}""")));
    }

    [Fact]
    public void AnUndocumentedStatusIsAnErrorUnlessThereIsADefaultOrARange()
    {
        var status = Assert.Single(Respond("getPet", Json("{}", 500)));
        Assert.Equal(("status", "status", "500"), (status.Path, status.Rule, status.Actual));
        Assert.Contains("200, 404", status.Expected, StringComparison.Ordinal);

        // listPets has a default response, in problem+json.
        Assert.Empty(Respond("listPets", new ApiContractResponse(503, "application/problem+json", [], """{"title":"Down"}""", null)));
        Assert.Equal("required", Assert.Single(Respond("listPets", new ApiContractResponse(503, "application/problem+json", [], """{"status":503}""", null))).Rule);
        // inventory documents 2XX.
        Assert.Empty(Respond("inventory", Json("""{"cat":3}""", 206)));
        Assert.Equal("status", Assert.Single(Respond("inventory", Json("{}", 404))).Rule);
    }

    [Fact]
    public void TheContentTypeMustBeOneTheStatusDocuments()
    {
        var wrong = Assert.Single(Respond("getPet", new ApiContractResponse(200, "text/html", [], "<p>Rex</p>", null)));
        Assert.Equal(("content-type", "content-type", "text/html"), (wrong.Path, wrong.Rule, wrong.Actual));
        // Parameters do not count.
        Assert.Empty(Respond("getPet", new ApiContractResponse(200, "application/json; charset=utf-8", [], Rex, null)));
        // The 404 documents no body.
        Assert.Empty(Respond("getPet", new ApiContractResponse(404, null, [], "", null)));
        Assert.Equal("content-type", Assert.Single(Respond("getPet", Json("""{"error":"no"}""", 404))).Rule);
        // A body without a type, where one is documented.
        Assert.Equal("content-type", Assert.Single(Respond("getPet", new ApiContractResponse(200, null, [], Rex, null))).Rule);
    }

    [Fact]
    public void ABodyThatIsNotJsonOrIsCutIsReported()
    {
        var broken = Assert.Single(Respond("getPet", Json("{\"id\":")));
        Assert.Equal(("", "json", ApiContractSeverity.Error), (broken.Path, broken.Rule, broken.Severity));
        Assert.Equal("(body)", broken.Where);
        Assert.Equal("json", Assert.Single(Respond("getPet", Json(""))).Rule);

        var cut = Assert.Single(Respond("getPet", new ApiContractResponse(200, "application/json", [], "{\"id\":1", "Cut at 128 KB.")));
        Assert.Equal(("body", ApiContractSeverity.Warning), (cut.Rule, cut.Severity));
        // HEAD has no body to check.
        Assert.Empty(Respond("getPet", new ApiContractResponse(200, "application/json", [], "", null), "HEAD"));
    }

    [Fact]
    public void ARequiredHeaderMustBeThere()
    {
        var missing = Assert.Single(Respond("listPets", Json($"[{Rex}]")));
        Assert.Equal(("headers/X-Total-Count", "header", "missing"), (missing.Path, missing.Rule, missing.Actual));
        Assert.Empty(Respond("listPets", Json($"[{Rex}]", 200, ("x-total-count", "1"))));
    }

    [Fact]
    public void ADeprecatedOperationIsAWarning()
    {
        var finding = Assert.Single(Respond("petPhoto", new ApiContractResponse(200, "image/png", [], "", "A binary body is not kept.")));
        Assert.Equal(("deprecated", ApiContractSeverity.Warning), (finding.Rule, finding.Severity));
    }

    [Fact]
    public void TheBodyIsHeldAgainstItsSchema()
    {
        var findings = Respond("listPets", Json("""[{"id":0,"name":"","kind":"cow","extra":true,"born":"yesterday","code":"abc"}]""", 200, ("X-Total-Count", "1")));
        Assert.Equal(
            ["/0/born format", "/0/code pattern", "/0/extra additionalProperties", "/0/id minimum", "/0/kind enum", "/0/name minLength"],
            findings.Select(finding => finding.Path + " " + finding.Rule).Order(StringComparer.Ordinal));
    }
}
