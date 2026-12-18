using System.Xml.Linq;
using WpfStudio.Api.Import;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

/// <summary>Requests made from a WSDL, sent to a local server that answers like a SOAP service.</summary>
public sealed class ApiWsdlSendTests
{
    private const string Answer = """
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
          <s:Body><AddResponse xmlns="http://example.com/calculator"><result>0</result></AddResponse></s:Body>
        </s:Envelope>
        """;

    private const string Fault = """
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
          <s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>The numbers are missing.</faultstring></s:Fault></s:Body>
        </s:Envelope>
        """;

    [Fact]
    public async Task ARequestFromTheWsdlIsSentAsSoapAndItsTestFailsOnAFault()
    {
        await using var server = new TestServer((_, count) => count == 1
            ? TestServer.Response(200, "OK", Answer, "Content-Type: text/xml; charset=utf-8")
            : TestServer.Response(500, "Internal Server Error", Fault, "Content-Type: text/xml; charset=utf-8"));
        var collection = (await ApiImporter.ImportAsync(ApiWsdlTestDocuments.Calculator(server.Address + "/Calculator.svc"), server.Address + "/Calculator.svc?wsdl", null, CancellationToken.None)).Collection!;
        var add = collection.Folders[0].Requests[0];
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var variables = new VariableResolver(collection.Variables);

        var answered = await sender.SendAsync(add, collection, null, CancellationToken.None);
        var passed = ResponseChecks.Evaluate(add, answered, variables);

        var received = Assert.Single(server.Requests);
        Assert.Equal(("POST", "/Calculator.svc"), (received.Method, received.Target));
        Assert.Equal("text/xml; charset=utf-8", received.Header("Content-Type"));
        Assert.Equal("\"http://example.com/calculator/Add\"", received.Header("SOAPAction"));
        var sent = XDocument.Parse(received.Body).Root!;
        Assert.Equal(XName.Get("Envelope", "http://schemas.xmlsoap.org/soap/envelope/"), sent.Name);
        Assert.Equal(["0", "0"], sent.Descendants(XName.Get("Add", ApiWsdlTestDocuments.CalculatorNamespace)).Single().Elements().Select(element => element.Value));
        Assert.True(passed.AllPassed, string.Join(" ", passed.Tests.Select(test => test.Message)));
        Assert.Equal("Body does not contain :Fault>", Assert.Single(passed.Tests).Description);

        var faulted = await sender.SendAsync(add, collection, null, CancellationToken.None);
        var failed = ResponseChecks.Evaluate(add, faulted, variables);

        Assert.False(failed.AllPassed);
        Assert.Equal("The body contains ':Fault>'.", Assert.Single(failed.Tests).Message);
    }

    [Fact]
    public async Task ASoap12RequestSendsTheActionInItsContentTypeOnly()
    {
        await using var server = new TestServer((_, _) => TestServer.Response(200, "OK", Answer.Replace("http://schemas.xmlsoap.org/soap/envelope/", "http://www.w3.org/2003/05/soap-envelope", StringComparison.Ordinal), "Content-Type: application/soap+xml"));
        var collection = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(server.Address + "/Calculator.svc"), "calculator.wsdl").Collection!;
        var add = collection.Folders[1].Requests[0];
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);

        var response = await sender.SendAsync(add, collection, null, CancellationToken.None);

        var received = Assert.Single(server.Requests);
        Assert.Equal("/Calculator.svc/soap12", received.Target);
        Assert.Equal("application/soap+xml; charset=utf-8; action=\"http://example.com/calculator/Add\"", received.Header("Content-Type"));
        Assert.Null(received.Header("SOAPAction"));
        Assert.Equal(XName.Get("Envelope", "http://www.w3.org/2003/05/soap-envelope"), XDocument.Parse(received.Body).Root!.Name);
        Assert.True(ResponseChecks.Evaluate(add, response, new VariableResolver(collection.Variables)).AllPassed);
    }
}
