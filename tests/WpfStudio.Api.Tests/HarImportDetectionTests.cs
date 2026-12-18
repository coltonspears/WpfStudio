using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>
/// HAR and Insomnia are recognised after every other format, and take nothing away from them: the samples here are
/// those of the existing importers' tests (ImportTests), run through the detection unchanged.
/// </summary>
public sealed class HarImportDetectionTests
{
    private const string OpenApiYaml = """
        openapi: 3.1.0
        info:
          title: Pet Store
          version: "1.0"
        servers:
          - url: https://{region}.example.com/v1
            variables:
              region: { default: eu }
        paths:
          /health:
            get:
              responses:
                "200": { description: ok }
        """;

    private const string Swagger = """
        {
          "swagger": "2.0",
          "info": { "title": "Old API", "version": "1" },
          "host": "api.example.com",
          "basePath": "/v2/",
          "paths": { "/pets": { "get": { "responses": { "200": { "description": "ok" } } } } }
        }
        """;

    private const string Postman = """
        {
          "info": { "name": "Shop", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
          "variable": [ { "key": "baseUrl", "value": "https://shop.example.com" } ],
          "item": [ { "name": "Create order", "request": { "method": "POST", "url": "{{baseUrl}}/orders" } } ]
        }
        """;

    private const string PostmanEnvironment = """{ "name": "Staging", "_postman_variable_scope": "environment", "values": [ { "key": "region", "value": "eu", "enabled": true } ] }""";

    [Fact]
    public void AnOpenApiDocumentIsStillOpenApi() => Assert.Equal("OpenAPI 3.1.0", ApiImporter.Import(OpenApiYaml, "openapi.yaml").Format);

    [Fact]
    public void ASwaggerDocumentIsStillSwagger() => Assert.Equal("Swagger 2.0", ApiImporter.Import(Swagger, "swagger.json").Format);

    [Fact]
    public void APostmanCollectionIsStillPostman() => Assert.Equal("Postman v2.1", ApiImporter.Import(Postman, "shop.postman_collection.json").Format);

    [Fact]
    public void APostmanEnvironmentIsStillAPostmanEnvironment()
    {
        var result = ApiImporter.Import(PostmanEnvironment, "staging.json");
        Assert.Equal("Postman environment", result.Format);
        Assert.NotNull(result.Environment);
    }

    [Fact]
    public void AWpfStudioExportIsStillAWpfStudioCollection()
    {
        var exported = ApiImporter.Export(new ApiCollection { Name = "Mine", Requests = [new ApiRequest { Name = "R", Url = "https://x.example.com" }] }, null);
        Assert.Equal("WpfStudio collection", ApiImporter.Import(exported, "mine.api.json").Format);
    }

    [Fact]
    public void ACurlCommandIsStillCurl() => Assert.Equal("curl command", ApiImporter.Import("curl https://shop.example.com/orders", "clipboard").Format);

    [Fact]
    public void AHarIsAHar() =>
        Assert.Equal("HAR 1.2", ApiImporter.Import("""{ "log": { "version": "1.2", "entries": [] } }""", "a.har").Format);

    [Fact]
    public void AnInsomniaExportIsInsomnia() =>
        Assert.Equal("Insomnia v4", ApiImporter.Import("""{ "_type": "export", "__export_format": 4, "resources": [] }""", "a.json").Format);

    [Fact]
    public void ALogWithoutEntriesIsNotAHar()
    {
        var exception = Assert.Throws<FormatException>(() => ApiImporter.Import("""{ "log": { "pages": [] } }""", "a.json"));
        Assert.Contains("an Insomnia export, a HAR file", exception.Message, StringComparison.Ordinal);
    }
}
