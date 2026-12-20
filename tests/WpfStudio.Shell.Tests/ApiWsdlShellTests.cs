using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>The API client's import buttons with a WSDL: from an address, as a WCF service publishes it, and from a file.</summary>
public sealed class ApiWsdlShellTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiWsdlShellTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];

    private static string Wsdl(string address) => $$"""
        <?xml version="1.0" encoding="utf-8"?>
        <wsdl:definitions name="Calculator" targetNamespace="http://tempuri.org/" xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/"
            xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:tns="http://tempuri.org/">
          <wsdl:types>
            <xsd:schema targetNamespace="http://tempuri.org/Imports">
              <xsd:import schemaLocation="{{address}}/Calculator.svc?xsd=xsd0" namespace="http://tempuri.org/"/>
            </xsd:schema>
          </wsdl:types>
          <wsdl:message name="ICalculator_Add_InputMessage"><wsdl:part name="parameters" element="tns:Add"/></wsdl:message>
          <wsdl:portType name="ICalculator">
            <wsdl:operation name="Add"><wsdl:input message="tns:ICalculator_Add_InputMessage"/></wsdl:operation>
          </wsdl:portType>
          <wsdl:binding name="BasicHttpBinding_ICalculator" type="tns:ICalculator">
            <soap:binding transport="http://schemas.xmlsoap.org/soap/http"/>
            <wsdl:operation name="Add">
              <soap:operation soapAction="http://tempuri.org/ICalculator/Add" style="document"/>
              <wsdl:input><soap:body use="literal"/></wsdl:input>
            </wsdl:operation>
          </wsdl:binding>
          <wsdl:service name="Calculator">
            <wsdl:port name="BasicHttpBinding_ICalculator" binding="tns:BasicHttpBinding_ICalculator"><soap:address location="{{address}}/Calculator.svc"/></wsdl:port>
          </wsdl:service>
        </wsdl:definitions>
        """;

    private const string Schema = """
        <xs:schema elementFormDefault="qualified" targetNamespace="http://tempuri.org/" xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Add">
            <xs:complexType>
              <xs:sequence>
                <xs:element minOccurs="0" name="a" type="xs:int"/>
                <xs:element minOccurs="0" name="b" type="xs:int"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private async Task<ApiClientViewModel> ClientAsync(IFileDialogService? files = null)
    {
        var client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, files ?? _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        await client.InitializeAsync();
        return client;
    }

    [Fact]
    public async Task AWsdlAddressImportsWithTheSchemasItImportsFromTheSameHost()
    {
        await using var server = new WsdlServer(target => target switch
        {
            "/Calculator.svc?wsdl" => null,
            "/Calculator.svc?xsd=xsd0" => Schema,
            _ => "",
        });
        server.Wsdl = Wsdl(server.Address);
        _dialogs.Prompts.Enqueue(server.Address + "/Calculator.svc?wsdl");
        var client = await ClientAsync();

        await client.ImportUrlCommand.ExecuteAsync(null);

        Assert.Equal("Imported Calculator from WSDL 1.1: 1 request.", client.Status);
        var collection = Assert.Single(client.Collections);
        Assert.Equal(server.Address + "/Calculator.svc", collection.Variables.Single(variable => variable.Key == "baseUrl").Value);
        var folder = Assert.Single(collection.Folders);
        Assert.Equal("BasicHttpBinding_ICalculator (SOAP 1.1)", folder.Name);
        var add = Assert.Single(folder.Requests);
        Assert.Equal(("POST", "{{baseUrl}}", BodyMode.Xml), (add.Method, add.Url, add.BodyMode));
        Assert.Contains("<tns:a>0</tns:a>", add.Body, StringComparison.Ordinal);
        Assert.Contains("/Calculator.svc?xsd=xsd0", server.Targets);
        Assert.Empty(_dialogs.Errors);
    }

    [Fact]
    public async Task AWsdlFileImportsFromTheFileDialogWhichOffersWsdlFiles()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "Calculator service.wsdl");
        // The schema import points at an address; a WSDL read from a file does not fetch it, and says so.
        await File.WriteAllTextAsync(path, Wsdl("http://127.0.0.1:9"));
        var files = new PickingFileDialog(path);
        var client = await ClientAsync(files);

        await client.ImportFileCommand.ExecuteAsync(null);

        Assert.Contains("*.wsdl", files.Filters.Single(), StringComparison.Ordinal);
        var collection = Assert.Single(client.Collections);
        Assert.Equal(("Calculator", "WSDL 1.1"), (collection.Name, collection.Source!.Format));
        Assert.StartsWith("Imported Calculator from WSDL 1.1: 1 request. 1 import was skipped: http://127.0.0.1:9/Calculator.svc?xsd=xsd0 (a WSDL read from a file imports only files, never addresses).", client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWsdl20FileIsRefusedWithAnError()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "service.wsdl");
        await File.WriteAllTextAsync(path, """<description xmlns="http://www.w3.org/ns/wsdl" targetNamespace="urn:example"/>""");
        var client = await ClientAsync(new PickingFileDialog(path));

        await client.ImportFileCommand.ExecuteAsync(null);

        Assert.Empty(client.Collections);
        Assert.StartsWith("Import: This is a WSDL 2.0 description", Assert.Single(_dialogs.Errors), StringComparison.Ordinal);
    }

    /// <summary>Picks the same file each time, and keeps the filters it was offered.</summary>
    private sealed class PickingFileDialog(string path) : IFileDialogService
    {
        public List<string> Filters { get; } = [];

        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null)
        {
            Filters.Add(filter);
            return Task.FromResult<string?>(path);
        }

        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Serves a WSDL and its schemas on the loopback interface, one connection per request. The answer for a target is
    /// what the function returns: null for the WSDL, empty for "not found".
    /// </summary>
    private sealed class WsdlServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Func<string, string?> _respond;
        private readonly Task _loop;

        public WsdlServer(Func<string, string?> respond)
        {
            _respond = respond;
            _listener.Start();
            _loop = ServeAsync();
        }

        public string Wsdl { get; set; } = "";
        public ConcurrentQueue<string> Targets { get; } = new();
        public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }
                using (client)
                {
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[8192];
                    while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0) break;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    var requestLine = head.ToString().Split("\r\n")[0].Split(' ');
                    var target = requestLine.Length > 1 ? requestLine[1] : "";
                    Targets.Enqueue(target);
                    var body = _respond(target) ?? Wsdl;
                    var status = body.Length == 0 ? "404 Not Found" : "200 OK";
                    var response = $"HTTP/1.1 {status}\r\nContent-Type: text/xml; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or IOException) { }
            _stop.Dispose();
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }
}
