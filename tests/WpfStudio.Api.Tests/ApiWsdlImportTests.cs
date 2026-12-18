using System.Xml.Linq;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>What a WSDL becomes: the collection's layout, the SOAP 1.1 and 1.2 headers, and the sample envelopes.</summary>
public sealed class ApiWsdlImportTests
{
    private static readonly XNamespace Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Calc = ApiWsdlTestDocuments.CalculatorNamespace;
    private static readonly XNamespace Ord = "urn:example:orders:types";

    [Fact]
    public void EachServiceAndPortIsAFolderNamedSoThe11And12PortsAreToldApart()
    {
        var result = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(), "calculator.wsdl");
        var collection = result.Collection!;

        Assert.Equal(("WSDL 1.1", "WSDL 1.1"), (result.Format, collection.Source!.Format));
        Assert.Equal("Calculator", collection.Name);
        Assert.Equal("Adds and divides numbers.", collection.Description);
        Assert.Empty(result.Warnings);
        Assert.Equal(["CalculatorSoap (SOAP 1.1)", "CalculatorSoap12 (SOAP 1.2)"], collection.Folders.Select(folder => folder.Name));
        Assert.All(collection.Folders, folder => Assert.Equal(["Add", "Divide"], folder.Requests.Select(request => request.Name)));
        Assert.Empty(collection.Requests);
        // The endpoint is the baseUrl variable, as in the OpenAPI import; the SOAP 1.2 port sits below it.
        Assert.Equal("http://calc.example.com/Calculator.svc", Assert.Single(collection.Variables, variable => variable.Key == "baseUrl").Value);
        Assert.Equal(["{{baseUrl}}", "{{baseUrl}}/soap12"], collection.Folders.Select(folder => folder.Requests[0].Url));
        Assert.All(collection.AllRequests(), entry => Assert.Equal(("POST", BodyMode.Xml), (entry.Request.Method, entry.Request.BodyMode)));
        Assert.Equal("Adds two whole numbers.\nOverflow wraps around.", collection.Folders[0].Requests[0].Description);
    }

    [Fact]
    public void Soap11SendsTextXmlAndASoapActionHeader()
    {
        var add = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(), "calculator.wsdl").Collection!.Folders[0].Requests[0];

        Assert.Equal([("Content-Type", "text/xml; charset=utf-8"), ("SOAPAction", "\"http://example.com/calculator/Add\"")], add.Headers.Select(header => (header.Key, header.Value)));
        Assert.Equal(Soap11 + "Envelope", XDocument.Parse(add.Body).Root!.Name);
    }

    [Fact]
    public void Soap12PutsTheActionInTheContentType()
    {
        var add = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(), "calculator.wsdl").Collection!.Folders[1].Requests[0];

        Assert.Equal([("Content-Type", "application/soap+xml; charset=utf-8; action=\"http://example.com/calculator/Add\"")], add.Headers.Select(header => (header.Key, header.Value)));
        var envelope = XDocument.Parse(add.Body).Root!;
        Assert.Equal(Soap12 + "Envelope", envelope.Name);
        Assert.Equal("soap12", envelope.GetPrefixOfNamespace(Soap12));
    }

    [Fact]
    public void EveryRequestChecksThatTheAnswerHasNoFault()
    {
        var collection = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(), "calculator.wsdl").Collection!;

        Assert.All(collection.AllRequests(), entry =>
        {
            var test = Assert.Single(entry.Request.Tests);
            Assert.Equal((TestSubject.Body, TestOperator.NotContains, ":Fault>"), (test.Subject, test.Operator, test.Expected));
        });
    }

    [Fact]
    public void TheEnvelopeHoldsTheInputWithSampleValuesAndDeclaresItsNamespacesOnce()
    {
        var divide = ApiImporter.Import(ApiWsdlTestDocuments.Calculator(), "calculator.wsdl").Collection!.Folders[0].Requests[1];
        var envelope = XDocument.Parse(divide.Body).Root!;

        var call = Assert.Single(envelope.Element(Soap11 + "Body")!.Elements());
        Assert.Equal(Calc + "Divide", call.Name);
        Assert.Equal([("dividend", "0"), ("divisor", "0"), ("rounding", "Down")], call.Elements().Select(element => (element.Name.LocalName, element.Value)));
        // The WSDL's own prefix is kept, and only the envelope declares namespaces.
        Assert.Equal("calc", envelope.GetPrefixOfNamespace(Calc));
        Assert.Equal(2, envelope.Attributes().Count(attribute => attribute.IsNamespaceDeclaration));
        Assert.DoesNotContain(envelope.Descendants().SelectMany(element => element.Attributes()), attribute => attribute.IsNamespaceDeclaration);
        Assert.Null(envelope.Element(Soap11 + "Header"));
        Assert.Contains("<!-- optional -->", divide.Body, StringComparison.Ordinal);
        Assert.StartsWith("<soap:Envelope", divide.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TypesComeFromImportedAndIncludedSchemasBesideTheFile()
    {
        using var folder = new ApiWsdlTestDocuments.OrdersFolder();

        var result = await ApiImporter.ImportAsync(folder.Text, folder.WsdlPath, null, CancellationToken.None);

        Assert.Empty(result.Warnings);
        var collection = result.Collection!;
        Assert.Equal(("OrderService", "OrdersPort (SOAP 1.1)"), (collection.Name, Assert.Single(collection.Folders).Name));
        Assert.Equal("https://orders.example.com/soap", collection.Variables.Single().Value);
        var request = Assert.Single(collection.AllRequests()).Request;
        Assert.Equal("Places an order.", request.Description);
        Assert.Equal("\"urn:example:orders#PlaceOrder\"", request.Headers.Single(header => header.Key == "SOAPAction").Value);
        var envelope = XDocument.Parse(request.Body).Root!;
        Assert.Equal("ord", envelope.GetPrefixOfNamespace(Ord));
        // The address type is in a schema included without a namespace of its own: its names take the includer's.
        Assert.Equal("NL", envelope.Descendants(Ord + "country").Single().Value);
        // The binding's soap:header goes into the envelope's header.
        Assert.Equal(["user", "tenant"], envelope.Element(Soap11 + "Header")!.Element(Ord + "Caller")!.Elements().Select(element => element.Name.LocalName));
    }

    [Fact]
    public void SamplesFollowTheSchemaSequenceOptionalRepeatedChoiceEnumerationAndRecursion()
    {
        using var folder = new ApiWsdlTestDocuments.OrdersFolder();
        var body = Assert.Single(ApiImporter.Import(folder.Text, folder.WsdlPath).Collection!.AllRequests()).Request.Body;
        var order = XDocument.Parse(body).Root!.Element(Soap11 + "Body")!.Element(Ord + "PlaceOrder")!;

        // A sequence in order, with a comment before each optional or repeated element and a choice's first branch.
        Assert.Equal(["customer", "repeats", "line", "optional", "note", "one of: email (shown), phone, fax", "email", "status", "category", "shipTo", "placed", "deliverOn", "express", "total"],
            order.Nodes().Select(node => node is XComment comment ? comment.Value.Trim() : ((XElement)node).Name.LocalName));
        Assert.Equal(("string", "Draft", "2024-01-01T12:00:00Z", "2024-01-01", "false"),
            (order.Element(Ord + "customer")!.Value, order.Element(Ord + "status")!.Value, order.Element(Ord + "placed")!.Value, order.Element(Ord + "deliverOn")!.Value, order.Element(Ord + "express")!.Value));
        // One item of the repeated element, with a simple-content price and its required attribute; the optional attribute is left out.
        var line = Assert.Single(order.Elements(Ord + "line"));
        Assert.Equal([("sku", "string"), ("quantity", "1"), ("price", "0")], line.Elements().Select(element => (element.Name.LocalName, element.Value)));
        Assert.Equal("string", (string?)line.Element(Ord + "price")!.Attribute("currency"));
        Assert.Equal("0", (string?)order.Attribute("version"));
        Assert.Null(order.Attribute("channel"));
        // Simple content that extends simple content keeps the base's attributes.
        var total = order.Element(Ord + "total")!;
        Assert.Equal(("0", "string", "0"), (total.Value, (string?)total.Attribute("currency"), (string?)total.Attribute("rate")));
        // A type that contains itself stops at its second appearance, with a comment saying so.
        var parent = order.Element(Ord + "category")!.Element(Ord + "parent")!;
        Assert.False(parent.HasElements);
        Assert.Equal("Category contains itself: not expanded again", parent.Nodes().OfType<XComment>().Single().Value.Trim());
    }

    [Fact]
    public void AnElementThatContainsItselfStopsAtItsSecondAppearanceAndAnElementNamedLikeItsTypeExpands()
    {
        XNamespace tree = "urn:example:tree";
        var body = Assert.Single(ApiImporter.Import(ApiWsdlTestDocuments.Tree, "tree.wsdl").Collection!.AllRequests()).Request.Body;
        var node = XDocument.Parse(body).Root!.Element(Soap11 + "Body")!.Element(tree + "Save")!.Element(tree + "Node")!;

        Assert.Equal("string", node.Element(tree + "label")!.Value);
        Assert.Equal("optional, repeats", node.Nodes().OfType<XComment>().Single().Value.Trim());
        var inner = node.Element(tree + "Node")!;
        Assert.False(inner.HasElements);
        Assert.Equal("Node contains itself: not expanded again", inner.Nodes().OfType<XComment>().Single().Value.Trim());
    }

    [Fact]
    public void DeepNestingStopsAtTheDepthCapWithAComment()
    {
        using var folder = new ApiWsdlTestDocuments.OrdersFolder();
        var body = Assert.Single(ApiWsdlImporter.Import(folder.Text, folder.WsdlPath, new ApiWsdlLimits { MaxSampleDepth = 2 }).Collection!.AllRequests()).Request.Body;
        var order = XDocument.Parse(body).Root!.Element(Soap11 + "Body")!.Element(Ord + "PlaceOrder")!;

        var street = order.Element(Ord + "shipTo")!.Element(Ord + "street")!;
        Assert.Equal("more than 2 levels deep: left out", street.Nodes().OfType<XComment>().Single().Value.Trim());
        Assert.Equal("string", order.Element(Ord + "customer")!.Value);
    }

    [Fact]
    public void RpcWrapsThePartsInTheOperationAndEncodedGetsANote()
    {
        var result = ApiImporter.Import(ApiWsdlTestDocuments.Weather, "weather.wsdl");
        var requests = result.Collection!.AllRequests().Select(entry => entry.Request).ToList();

        var forecast = XDocument.Parse(requests[0].Body).Root!.Element(Soap11 + "Body")!.Elements().Single();
        Assert.Equal(XName.Get("Forecast", "urn:example:weather:rpc"), forecast.Name);
        // rpc parts are unqualified elements named after the part.
        Assert.Equal([("city", "", "string"), ("days", "", "0")], forecast.Elements().Select(element => (element.Name.LocalName, element.Name.NamespaceName, element.Value)));
        Assert.Equal("\"\"", requests[0].Headers.Single(header => header.Key == "SOAPAction").Value);
        Assert.Equal("", requests[0].Description);

        Assert.Contains("rpc/encoded", requests[1].Description, StringComparison.Ordinal);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("Legacy uses rpc/encoded SOAP.", StringComparison.Ordinal));
    }

    [Fact]
    public void SeveralServicesGetAFolderEachWithTheirPortsInside()
    {
        var wsdl = ApiWsdlTestDocuments.Calculator().Replace("</wsdl:definitions>", """
            <wsdl:service name="Backup">
              <wsdl:port name="BackupSoap" binding="calc:CalculatorSoap"><soap:address location="http://backup.example.com/calc"/></wsdl:port>
              <wsdl:port name="BackupGet" binding="calc:Missing"/>
            </wsdl:service>
            </wsdl:definitions>
            """, StringComparison.Ordinal);

        var result = ApiImporter.Import(wsdl, "calculator.wsdl");
        var collection = result.Collection!;

        Assert.Equal("CalculatorService", collection.Name);
        Assert.Equal(["Calculator", "Backup"], collection.Folders.Select(folder => folder.Name));
        Assert.Equal(["BackupSoap (SOAP 1.1)"], collection.Folders[1].Folders.Select(folder => folder.Name));
        // Another host keeps its full address; the base is the first port's.
        Assert.Equal("http://backup.example.com/calc", collection.Folders[1].Folders[0].Requests[0].Url);
        Assert.Contains(result.Warnings, warning => warning.Contains("BackupGet", StringComparison.Ordinal) && warning.Contains("calc:Missing", StringComparison.Ordinal));
    }
}
