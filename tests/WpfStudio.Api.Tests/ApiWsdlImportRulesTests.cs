using System.Collections.Concurrent;
using WpfStudio.Api.Import;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

/// <summary>What the WSDL import reads and refuses: where imports may come from, the caps, and what a broken or foreign file says.</summary>
public sealed class ApiWsdlImportRulesTests
{
    private const string TypesSchema = """
        <xs:schema targetNamespace="urn:example:orders:types" elementFormDefault="qualified" xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Caller"><xs:complexType><xs:sequence><xs:element name="user" type="xs:string"/></xs:sequence></xs:complexType></xs:element>
          <xs:element name="PlaceOrder"><xs:complexType><xs:sequence><xs:element name="customer" type="xs:string"/></xs:sequence></xs:complexType></xs:element>
        </xs:schema>
        """;

    [Theory]
    [InlineData("C:/services/calculator.wsdl", "")]
    [InlineData("https://calc.example.com/Calculator.svc?wsdl", "")]
    [InlineData("https://calc.example.com/Calculator.svc?singleWsdl", "")]
    [InlineData("https://calc.example.com/Calculator.svc?wsdl=wsdl0", "")]
    [InlineData("calculator.xml", "\uFEFF  \n<definitions/>")]
    public void AWsdlIsRecognisedByItsNameOrAsXml(string location, string text) => Assert.True(ApiWsdlImporter.IsWsdl(text, location));

    [Theory]
    [InlineData("openapi.json", "{ \"openapi\": \"3.1.0\" }")]
    [InlineData("openapi.yaml", "openapi: 3.1.0")]
    [InlineData("https://petstore.example.com/openapi.json?format=wsdl", "{}")]
    [InlineData("https://petstore.example.com/openapi.json", "\n<!DOCTYPE html>\n<html><body>Sign in</body></html>")]
    [InlineData("https://petstore.example.com/openapi.json", "<HTML><body>Sign in</body></HTML>")]
    public void OtherFormatsAreNotTakenForAWsdl(string location, string text) => Assert.False(ApiWsdlImporter.IsWsdl(text, location));

    [Fact]
    public async Task OtherFormatsStillImportThroughTheAsyncImport()
    {
        var result = await ApiImporter.ImportAsync("openapi: 3.1.0\ninfo: { title: Pets, version: '1' }\npaths: {}", "openapi.yaml", null, CancellationToken.None);
        Assert.Equal("OpenAPI 3.1.0", result.Format);
    }

    [Fact]
    public void AnXmlFileImportsAsAWsdl()
    {
        var result = ApiImporter.Import("\uFEFF" + ApiWsdlTestDocuments.Calculator(), "calculator.xml");
        Assert.Equal(("WSDL 1.1", 4), (result.Format, result.Collection!.AllRequests().Count()));
    }

    [Fact]
    public void Wsdl20IsRefusedClearly()
    {
        var error = Assert.Throws<FormatException>(() => ApiImporter.Import("""<description xmlns="http://www.w3.org/ns/wsdl" targetNamespace="urn:x"/>""", "service.wsdl"));
        Assert.StartsWith("This is a WSDL 2.0 description, which the API client does not read", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "Line 3")]
    [InlineData("\uFEFF\n\r\n  \n", "Line 6")]
    public void MalformedXmlSaysOnWhichLineOfTheFile(string before, string line)
    {
        var error = Assert.Throws<FormatException>(() => ApiImporter.Import(before + "<definitions xmlns=\"http://schemas.xmlsoap.org/wsdl/\">\n  <types>\n</definitions>", "broken.wsdl"));
        Assert.StartsWith("This is not well-formed XML, so it cannot be read as a WSDL:", error.Message, StringComparison.Ordinal);
        Assert.Contains(line, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADoctypeIsRefusedAndItsEntitiesAreNeverRead()
    {
        var secret = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiWsdl-entity-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(secret, "not to be read");
        try
        {
            var text = $"""
                <?xml version="1.0"?>
                <!DOCTYPE definitions [ <!ENTITY outside SYSTEM "{new Uri(secret).AbsoluteUri}"> ]>
                <definitions xmlns="http://schemas.xmlsoap.org/wsdl/"><documentation>&outside;</documentation></definitions>
                """;
            var error = Assert.Throws<FormatException>(() => ApiImporter.Import(text, "entity.wsdl"));
            Assert.Contains("<!DOCTYPE", error.Message, StringComparison.Ordinal);
            Assert.Contains("on line 2", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("not to be read", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Theory]
    [InlineData("<schema xmlns=\"http://www.w3.org/2001/XMLSchema\"/>", "This is an XML schema (XSD), not a WSDL.")]
    [InlineData("<project>\n  <name/>\n</project>", "This XML is not a WSDL: its root element, on line 1, is <project>")]
    [InlineData("\n\n<project/>", "This XML is not a WSDL: its root element, on line 3, is <project>")]
    public void OtherXmlSaysWhatItIs(string text, string expected) =>
        Assert.StartsWith(expected, Assert.Throws<FormatException>(() => ApiImporter.Import(text, "thing.xml")).Message, StringComparison.Ordinal);

    [Fact]
    public async Task ImportsDeeperThanTheCapAreSkippedAndNamed()
    {
        using var folder = new ApiWsdlTestDocuments.OrdersFolder();

        var result = await ApiWsdlImporter.ImportAsync(folder.Text, folder.WsdlPath, null, CancellationToken.None, new ApiWsdlLimits { MaxImportDepth = 1 });

        Assert.Contains(result.Warnings, warning => warning == "1 import was skipped: common.xsd (more than 1 imports deep).");
        Assert.Contains(result.Warnings, warning => warning == "1 type or element the samples need is in no schema that was read, so the samples leave it empty: Address (urn:example:orders:types).");
        Assert.Contains("<!-- type Address is in no schema that was read -->", Assert.Single(result.Collection!.AllRequests()).Request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportsPastTheSizeCapAreSkipped()
    {
        using var folder = new ApiWsdlTestDocuments.OrdersFolder();

        var result = await ApiWsdlImporter.ImportAsync(folder.Text, folder.WsdlPath, null, CancellationToken.None, new ApiWsdlLimits { MaxImportBytes = 100 });

        Assert.Contains(result.Warnings, warning => warning == "1 import was skipped: schemas/order-types.xsd (it would take what the import reads past 100 bytes).");
    }

    [Fact]
    public async Task AWsdlFromAFileNeverFetchesAnAddressAndSaysWhatWasMissing()
    {
        var wsdl = ApiWsdlTestDocuments.Orders(extraImports: """<xs:import namespace="urn:other" schemaLocation="http://schemas.example.com/other.xsd"/><xs:import namespace="urn:gone" schemaLocation="gone.xsd"/>""");
        using var folder = new ApiWsdlTestDocuments.OrdersFolder(wsdl);
        var fetched = new ConcurrentQueue<Uri>();

        var result = await ApiWsdlImporter.ImportAsync(folder.Text, folder.WsdlPath, (address, _) =>
        {
            fetched.Enqueue(address);
            return Task.FromResult("");
        }, CancellationToken.None);

        Assert.Empty(fetched);
        var skipped = Assert.Single(result.Warnings);
        Assert.Contains("http://schemas.example.com/other.xsd (a WSDL read from a file imports only files, never addresses)", skipped, StringComparison.Ordinal);
        Assert.Contains("gone.xsd (the file was not found)", skipped, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWsdlFromAnAddressFetchesImportsOnlyFromItsOwnHostAndFollowsNoRedirect()
    {
        await using var server = new TestServer((request, _) => request.Target switch
        {
            "/schemas/types.xsd" => TestServer.Response(200, "OK", TypesSchema, "Content-Type: text/xml"),
            "/schemas/moved.xsd" => TestServer.Response(302, "Found", "", $"Location: http://localhost:{request.Header("Host")!.Split(':')[1]}/elsewhere.xsd"),
            _ => TestServer.Response(404, "Not Found", ""),
        });
        var otherHost = $"http://localhost:{server.Port}/schemas/other.xsd";
        var wsdl = ApiWsdlTestDocuments.Orders(typesLocation: "schemas/types.xsd",
            extraImports: $"""<xs:import namespace="urn:other" schemaLocation="{otherHost}"/><xs:import namespace="urn:moved" schemaLocation="schemas/moved.xsd"/>""");
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);

        var result = await ApiImporter.ImportAsync(wsdl, server.Address + "/orders.svc?wsdl", ApiWsdlImporter.FetchThrough(sender), CancellationToken.None);

        // Nothing went to the other host, nor to where the redirect pointed.
        Assert.Equal(["/schemas/moved.xsd", "/schemas/types.xsd"], server.Requests.Select(request => request.Target).Order(StringComparer.Ordinal));
        var skipped = Assert.Single(result.Warnings, warning => warning.StartsWith("2 imports were skipped:", StringComparison.Ordinal));
        Assert.Contains($"{otherHost} (not on 127.0.0.1, where the WSDL came from)", skipped, StringComparison.Ordinal);
        Assert.Contains("schemas/moved.xsd (could not be fetched: the server answered 302 Found)", skipped, StringComparison.Ordinal);
        Assert.EndsWith("For a WCF service, import the address ending in ?singleWsdl, which holds every schema.", skipped, StringComparison.Ordinal);
        // The schema from the WSDL's own host was read.
        Assert.Contains("<ord:customer>string</ord:customer>", Assert.Single(result.Collection!.AllRequests()).Request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFetchThatFailsSkipsTheImportAndCancellingStopsTheImport()
    {
        var wsdl = ApiWsdlTestDocuments.Orders(typesLocation: "https://orders.example.com/types.xsd");
        var failed = await ApiWsdlImporter.ImportAsync(wsdl, "https://orders.example.com/soap?wsdl", (_, _) => throw new ApiRequestException("no route to the host."), CancellationToken.None);
        Assert.Contains(failed.Warnings, warning => warning.Contains("https://orders.example.com/types.xsd (could not be fetched: no route to the host)", StringComparison.Ordinal));

        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ApiWsdlImporter.ImportAsync(wsdl, "https://orders.example.com/soap?wsdl", (_, token) =>
        {
            cancel.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult("");
        }, cancel.Token));
    }
}
