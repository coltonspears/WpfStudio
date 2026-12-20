using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>Fetches a WSDL or schema that a WSDL imports, by its address, or throws with a message that says why it could not.</summary>
public delegate Task<string> ApiWsdlFetch(Uri address, CancellationToken cancellationToken);

/// <summary>
/// Turns a WSDL 1.1 document into a collection of SOAP requests ready to send. For each service, port and operation
/// there is a POST to the port's address with the headers its SOAP 1.1 or 1.2 binding asks for, and a complete envelope
/// filled with sample values from the schemas, inline or imported. The address becomes the <c>{{baseUrl}}</c> variable
/// as in the OpenAPI import, the operation's documentation becomes the request's description, and every request checks
/// that the answer holds no SOAP Fault. WSDL 2.0 is recognised and refused with a clear message.
/// </summary>
public static class ApiWsdlImporter
{
    public const string Format = "WSDL 1.1";
    /// <summary>What a SOAP Fault's tags end with, whatever prefix the server gives the envelope's namespace.</summary>
    public const string FaultMarker = ":Fault>";
    private static readonly XNamespace Wsdl = ApiWsdlLoader.WsdlNamespace;
    private static readonly XNamespace Soap11 = "http://schemas.xmlsoap.org/wsdl/soap/";
    private static readonly XNamespace Soap12 = "http://schemas.xmlsoap.org/wsdl/soap12/";
    private static readonly XNamespace Envelope11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Envelope12 = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XmlWriterSettings Indented = new() { OmitXmlDeclaration = true, Indent = true, IndentChars = "  ", NewLineChars = "\n" };

    /// <summary>
    /// A <c>.wsdl</c> file, an address ending in <c>?wsdl</c> or <c>?singleWsdl</c>, or any XML but a web page: no other
    /// format the import reads is XML, and a web page (a sign-in page, say) keeps the import's general message.
    /// </summary>
    public static bool IsWsdl(string text, string location)
    {
        if (location.EndsWith(".wsdl", StringComparison.OrdinalIgnoreCase)) return true;
        if (Uri.TryCreate(location, UriKind.Absolute, out var address) && address.Scheme is "http" or "https"
            && (address.Query.Equals("?wsdl", StringComparison.OrdinalIgnoreCase) || address.Query.StartsWith("?wsdl=", StringComparison.OrdinalIgnoreCase)
                || address.Query.Equals("?singleWsdl", StringComparison.OrdinalIgnoreCase)))
            return true;
        var start = text.AsSpan().TrimStart('\uFEFF').TrimStart();
        return start is ['<', ..] && !start.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) && !start.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads a WSDL, following its imports from files only: an import from an address is skipped and named in the
    /// warnings. <see cref="ImportAsync"/> also fetches those.
    /// </summary>
    public static ImportResult Import(string text, string location, ApiWsdlLimits? limits = null)
    {
        limits ??= ApiWsdlLimits.Default;
        var loader = new ApiWsdlLoader(text, location, limits);
        while (loader.Next() is { } pending)
        {
            if (!pending.Address.IsFile)
            {
                loader.Skip(pending, "addresses are fetched only by the API client's import");
                continue;
            }
            if (FileProblem(loader, pending) is { } problem)
            {
                loader.Skip(pending, problem);
                continue;
            }
            try
            {
                loader.Accept(pending, File.ReadAllBytes(pending.Address.LocalPath));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                loader.Skip(pending, "could not be read: " + exception.Message);
            }
        }
        return Build(loader, location, limits);
    }

    /// <summary>
    /// Reads a WSDL and the WSDLs and schemas it imports: files beside a WSDL read from a file, and addresses on the
    /// same host, fetched through <paramref name="fetch"/>, for a WSDL read from an address.
    /// </summary>
    public static async Task<ImportResult> ImportAsync(string text, string location, ApiWsdlFetch? fetch, CancellationToken cancellationToken, ApiWsdlLimits? limits = null)
    {
        limits ??= ApiWsdlLimits.Default;
        var loader = new ApiWsdlLoader(text, location, limits);
        while (loader.Next() is { } pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pending.Address.IsFile)
            {
                if (FileProblem(loader, pending) is { } problem)
                {
                    loader.Skip(pending, problem);
                    continue;
                }
                byte[] bytes;
                try
                {
                    bytes = await File.ReadAllBytesAsync(pending.Address.LocalPath, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    loader.Skip(pending, "could not be read: " + exception.Message);
                    continue;
                }
                loader.Accept(pending, bytes);
                continue;
            }
            if (fetch is null)
            {
                loader.Skip(pending, "nothing to fetch it with");
                continue;
            }
            string fetched;
            try
            {
                fetched = await fetch(pending.Address, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                loader.Skip(pending, "could not be fetched: " + exception.Message.TrimEnd('.'));
                continue;
            }
            loader.Accept(pending, fetched);
        }
        return Build(loader, location, limits);
    }

    /// <summary>
    /// Fetches imports through the API client's sender, so the proxy in Settings applies. Redirects are not followed:
    /// one could lead to another host, around the same-host rule.
    /// </summary>
    public static ApiWsdlFetch FetchThrough(ApiSender sender) => async (address, cancellationToken) =>
    {
        var request = new ApiRequest
        {
            Url = address.AbsoluteUri,
            Headers = [new KeyValue("Accept", "application/xml, text/xml, */*")],
            Settings = new RequestSettings { FollowRedirects = false, TimeoutSeconds = 30 },
        };
        var response = await sender.SendAsync(request, null, null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess) throw new ApiRequestException($"the server answered {response.StatusCode} {response.ReasonPhrase}");
        if (response.Truncated) throw new ApiRequestException("it is larger than the API client reads");
        return response.Text;
    };

    private static string? FileProblem(ApiWsdlLoader loader, ApiWsdlPending pending)
    {
        try
        {
            var file = new FileInfo(pending.Address.LocalPath);
            return file.Exists ? loader.TooLarge(file.Length) : "the file was not found";
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException)
        {
            return "not a path that can be read";
        }
    }

    // ------------------------------------------------------------------ the collection

    private sealed record Port(string? Service, string? ServiceDocumentation, string Name, XElement Binding, bool Soap12, string? Address);

    private static ImportResult Build(ApiWsdlLoader loader, string location, ApiWsdlLimits limits)
    {
        var warnings = new List<string>();
        var wsdl = new Definitions(loader.Definitions);
        var samples = new ApiWsdlSamples(new ApiWsdlSchemas(loader.Schemas), limits);
        var prefixes = PreferredPrefixes(loader.Documents);
        var root = loader.Definitions[0];
        var ports = Ports(wsdl, loader, warnings);
        var baseUrl = BaseUrl(ports, loader, warnings);
        var collection = new ApiCollection
        {
            Name = CollectionName(wsdl, root, location),
            Description = Documentation(root) ?? (wsdl.Services.Count == 1 ? Documentation(wsdl.Services[0]) : null) ?? "",
            Source = new ApiSource { Format = Format, Location = location },
        };
        collection.Variables.Add(new KeyValue("baseUrl", baseUrl) { Description = "The service address every request goes to" });

        var encoded = new List<string>();
        var services = ports.GroupBy(port => port.Service).ToList();
        foreach (var service in services)
        {
            var folders = collection.Folders;
            if (services.Count > 1)
            {
                var serviceFolder = new ApiFolder { Name = service.Key ?? "Bindings", Description = service.First().ServiceDocumentation ?? "" };
                collection.Folders.Add(serviceFolder);
                folders = serviceFolder.Folders;
            }
            foreach (var port in service)
            {
                var folder = new ApiFolder
                {
                    Name = $"{port.Name} (SOAP {(port.Soap12 ? "1.2" : "1.1")})",
                    Description = $"The binding {(string?)port.Binding.Attribute("name")}" + (port.Address is { } address ? " at " + address : ", with no address in the WSDL"),
                };
                foreach (var operation in port.Binding.Elements(Wsdl + "operation"))
                    folder.Requests.Add(Request(port, operation, wsdl, samples, prefixes, baseUrl, encoded, warnings));
                folders.Add(folder);
            }
        }

        if (!collection.AllRequests().Any()) warnings.Add("The WSDL describes no SOAP operations.");
        if (encoded.Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } encodedNames)
            warnings.Add($"{Names(encodedNames)} {(encodedNames.Count == 1 ? "uses" : "use")} rpc/encoded SOAP. Such services usually expect xsi:type attributes and encoding the samples leave out, so these requests rarely work as they are.");
        if (loader.Skipped.Count > 0)
            warnings.Add($"{Count(loader.Skipped.Count, "import was", "imports were")} skipped: {string.Join("; ", loader.Skipped.Take(5))}{(loader.Skipped.Count > 5 ? $"; and {loader.Skipped.Count - 5} more" : "")}."
                + (loader.FromWeb && loader.Skipped.Any(skipped => skipped.Contains("where the WSDL came from", StringComparison.Ordinal)) ? " For a WCF service, import the address ending in ?singleWsdl, which holds every schema." : ""));
        if (samples.Missing.Count > 0)
            warnings.Add($"{Count(samples.Missing.Count, "type or element the samples need is", "types or elements the samples need are")} in no schema that was read, so the samples leave {(samples.Missing.Count == 1 ? "it" : "them")} empty: {Names(samples.Missing.ToList())}.");
        return new ImportResult(collection, null, null, warnings, Format);
    }

    private static ApiRequest Request(Port port, XElement operation, Definitions wsdl, ApiWsdlSamples samples, IReadOnlyDictionary<string, string> prefixes, string baseUrl,
        List<string> encoded, List<string> warnings)
    {
        var soap = port.Soap12 ? Soap12 : Soap11;
        var name = (string?)operation.Attribute("name") ?? "Operation";
        var soapOperation = operation.Element(soap + "operation");
        var action = ((string?)soapOperation?.Attribute("soapAction"))?.Trim() ?? "";
        var style = (string?)soapOperation?.Attribute("style") ?? (string?)port.Binding.Element(soap + "binding")?.Attribute("style") ?? "document";
        var input = operation.Element(Wsdl + "input");
        var body = input?.Element(soap + "body");
        var headers = input?.Elements(soap + "header").ToList() ?? [];
        var isEncoded = (string?)body?.Attribute("use") == "encoded" || headers.Any(header => (string?)header.Attribute("use") == "encoded");
        if (isEncoded) encoded.Add(name);

        var abstractOperation = wsdl.Operation(port.Binding, operation);
        if (abstractOperation is null) warnings.Add($"The operation {name} of the binding {(string?)port.Binding.Attribute("name")} (line {ApiWsdlLoader.Line(operation)}) is not in its port type, so its body is empty.");
        var message = abstractOperation?.Element(Wsdl + "input") is { } abstractInput ? wsdl.Find(wsdl.Messages, abstractInput, "message") : null;
        if (abstractOperation?.Element(Wsdl + "input") is { } declaredInput && message is null)
            warnings.Add($"The input of {name} (line {ApiWsdlLoader.Line(declaredInput)}) names the message {(string?)declaredInput.Attribute("message")}, which the WSDL does not define.");

        samples.Begin();
        var headerContent = new List<XElement>();
        foreach (var header in headers)
        {
            var headerMessage = wsdl.Find(wsdl.Messages, header, "message");
            var part = headerMessage?.Elements(Wsdl + "part").FirstOrDefault(candidate => (string?)candidate.Attribute("name") == (string?)header.Attribute("part"));
            if (part is not null && Part(part, samples) is { } content) headerContent.Add(content);
        }
        var listed = ((string?)body?.Attribute("parts"))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var bodyContent = (message?.Elements(Wsdl + "part") ?? [])
            .Where(part => listed is null || listed.Contains((string?)part.Attribute("name") ?? "", StringComparer.Ordinal))
            .Select(part => Part(part, samples)).OfType<XElement>().ToList();
        // An rpc call wraps its parts in an element named after the operation, in the namespace the binding gives.
        if (style == "rpc" && ApiWsdlSchemas.Name(name, (string?)body?.Attribute("namespace") ?? (string?)port.Binding.Parent?.Attribute("targetNamespace") ?? "") is { } wrapper)
            bodyContent = [new XElement(wrapper, bodyContent)];

        var description = Documentation(abstractOperation) ?? Documentation(operation) ?? "";
        if (isEncoded) description = (description + "\n\nThis operation uses rpc/encoded SOAP: the service may expect xsi:type attributes that the sample leaves out.").Trim();
        return new ApiRequest
        {
            Name = name,
            Method = "POST",
            Url = UrlFor(port.Address, baseUrl),
            Headers = port.Soap12
                ? [new KeyValue("Content-Type", "application/soap+xml; charset=utf-8" + (action.Length > 0 ? $"; action=\"{action}\"" : ""))]
                : [new KeyValue("Content-Type", "text/xml; charset=utf-8"), new KeyValue("SOAPAction", "\"" + action + "\"")],
            BodyMode = BodyMode.Xml,
            Body = Envelope(port.Soap12, headerContent, bodyContent, prefixes),
            Description = description,
            Tests = [new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.NotContains, Expected = FaultMarker }],
        };
    }

    /// <summary>A part's sample: its element, or an unqualified element named after it with the content of its type.</summary>
    private static XElement? Part(XElement part, ApiWsdlSamples samples)
    {
        if (ApiWsdlSchemas.Resolve(part, (string?)part.Attribute("element")) is { } element) return samples.GlobalElement(element);
        if (ApiWsdlSchemas.Resolve(part, (string?)part.Attribute("type")) is { } type && ApiWsdlSchemas.Name((string?)part.Attribute("name"), "") is { } name) return samples.OfType(name, type);
        return null;
    }

    private static string Envelope(bool soap12, List<XElement> headers, List<XElement> body, IReadOnlyDictionary<string, string> prefixes)
    {
        var soap = soap12 ? Envelope12 : Envelope11;
        var envelope = new XElement(soap + "Envelope");
        if (headers.Count > 0) envelope.Add(new XElement(soap + "Header", headers));
        envelope.Add(new XElement(soap + "Body", body));
        Declare(envelope, soap12 ? "soap12" : "soap", prefixes);
        var text = new StringBuilder();
        using (var writer = XmlWriter.Create(text, Indented)) envelope.WriteTo(writer);
        return text.ToString();
    }

    /// <summary>Declares every namespace the envelope uses once, on the envelope, with the prefix the WSDL gave it when that reads well.</summary>
    private static void Declare(XElement envelope, string soapPrefix, IReadOnlyDictionary<string, string> preferred)
    {
        var used = new List<string>();
        foreach (var element in envelope.DescendantsAndSelf())
        {
            Use(element.Name.NamespaceName);
            foreach (var attribute in element.Attributes()) Use(attribute.Name.NamespaceName);
        }
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "soap", "soap12", "xsi", "xsd" };
        foreach (var ns in used)
        {
            var prefix = ns == envelope.Name.NamespaceName ? soapPrefix : Prefix(ns, preferred, taken);
            taken.Add(prefix);
            envelope.Add(new XAttribute(XNamespace.Xmlns + prefix, ns));
        }

        void Use(string ns)
        {
            if (ns.Length > 0 && ns != XNamespace.Xml.NamespaceName && ns != XNamespace.Xmlns.NamespaceName && !used.Contains(ns)) used.Add(ns);
        }
    }

    private static string Prefix(string ns, IReadOnlyDictionary<string, string> preferred, HashSet<string> taken)
    {
        if (preferred.TryGetValue(ns, out var own) && Readable(own) && !taken.Contains(own)) return own;
        var stem = Derive(ns);
        var prefix = stem;
        for (var number = 2; taken.Contains(prefix); number++) prefix = stem + number.ToString(CultureInfo.InvariantCulture);
        return prefix;
    }

    /// <summary>A prefix a person would recognise: not a generated one such as <c>q1</c> or <c>ns2</c>.</summary>
    private static bool Readable(string prefix)
    {
        var stem = prefix.TrimEnd("0123456789".ToCharArray());
        return stem.Length > 0 && !prefix.StartsWith("xml", StringComparison.OrdinalIgnoreCase) && !(stem.Length < prefix.Length && stem is "q" or "n" or "ns" or "p");
    }

    /// <summary>A prefix made from a namespace: a host's first label (tempuri), or a path's last word (orders, models).</summary>
    private static string Derive(string ns)
    {
        var segments = ns.Split(['/', ':', '#', '?', '=', '&'], StringSplitOptions.RemoveEmptyEntries).ToList();
        var web = segments.Count > 0 && segments[0] is "http" or "https";
        if (segments.Count > 0 && segments[0] is "http" or "https" or "urn") segments.RemoveAt(0);
        for (var index = segments.Count - 1; index >= 0; index--)
        {
            var words = segments[index].Split('.', StringSplitOptions.RemoveEmptyEntries);
            var word = web && index == 0 ? words.FirstOrDefault(label => !label.Equals("www", StringComparison.OrdinalIgnoreCase)) : words.LastOrDefault();
            word = new string((word ?? "").Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
            if (word.Length > 0 && char.IsAsciiLetter(word[0]) && !word.StartsWith("xml", StringComparison.Ordinal)) return word.Length > 12 ? word[..12] : word;
        }
        return "ns";
    }

    /// <summary>The prefix each namespace was first declared with in the documents read, the WSDL's own first.</summary>
    private static Dictionary<string, string> PreferredPrefixes(IEnumerable<XDocument> documents)
    {
        var preferred = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var document in documents)
            foreach (var attribute in document.Descendants().SelectMany(element => element.Attributes()))
                if (attribute.IsNamespaceDeclaration && attribute.Name.Namespace == XNamespace.Xmlns) preferred.TryAdd(attribute.Value, attribute.Name.LocalName);
        return preferred;
    }

    private static List<Port> Ports(Definitions wsdl, ApiWsdlLoader loader, List<string> warnings)
    {
        var ports = new List<Port>();
        var others = new List<string>();
        foreach (var service in wsdl.Services)
        {
            var serviceName = (string?)service.Attribute("name");
            foreach (var port in service.Elements(Wsdl + "port"))
            {
                var name = (string?)port.Attribute("name") ?? "Port";
                if (wsdl.Find(wsdl.Bindings, port, "binding") is not { } binding)
                {
                    warnings.Add($"The port {name} (line {ApiWsdlLoader.Line(port)}) uses the binding {(string?)port.Attribute("binding")}, which the WSDL does not define.");
                    continue;
                }
                if (SoapVersion(binding) is not { } soap12)
                {
                    others.Add(name);
                    continue;
                }
                var address = (string?)(port.Element((soap12 ? Soap12 : Soap11) + "address") ?? port.Element((soap12 ? Soap11 : Soap12) + "address"))?.Attribute("location");
                ports.Add(new Port(serviceName, Documentation(service), name, binding, soap12, Absolute(address, loader)));
            }
        }
        if (others.Count > 0) warnings.Add($"{Names(others)} {(others.Count == 1 ? "is not a SOAP port" : "are not SOAP ports")} (HTTP GET and POST bindings, for example) and {(others.Count == 1 ? "was" : "were")} left out.");
        // A WSDL that only describes bindings, for another to give an address, still has requests to send.
        if (ports.Count == 0)
            foreach (var binding in wsdl.Bindings.Values)
                if (SoapVersion(binding) is { } soap12) ports.Add(new Port(null, null, (string?)binding.Attribute("name") ?? "Binding", binding, soap12, null));
        return ports;
    }

    private static bool? SoapVersion(XElement binding) =>
        binding.Element(Soap11 + "binding") is not null ? false : binding.Element(Soap12 + "binding") is not null ? true : null;

    /// <summary>A port's address as an absolute http(s) address: as written, or resolved against the address the WSDL came from.</summary>
    private static string? Absolute(string? address, ApiWsdlLoader loader)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        address = address.Trim();
        if (Uri.TryCreate(address, UriKind.Absolute, out var absolute)) return absolute.Scheme is "http" or "https" ? absolute.AbsoluteUri : null;
        return loader.WebAddress is { } web && Uri.TryCreate(web, address, out var resolved) ? resolved.AbsoluteUri : null;
    }

    /// <summary>
    /// The part of the ports' addresses they share, cut at a whole path segment: the address itself for one port, the
    /// service's address when a SOAP 1.2 port sits below the SOAP 1.1 one.
    /// </summary>
    private static string BaseUrl(List<Port> ports, ApiWsdlLoader loader, List<string> warnings)
    {
        var addresses = ports.Select(port => port.Address).OfType<string>().ToList();
        if (addresses.Count == 0)
        {
            if (loader.WebAddress is { } web)
            {
                warnings.Add($"The WSDL gives no service address, so baseUrl is where the WSDL came from. Change it in the collection's variables if the service is elsewhere.");
                return web.GetLeftPart(UriPartial.Path);
            }
            warnings.Add("The WSDL gives no service address. Set baseUrl in the collection's variables.");
            return "http://localhost";
        }
        var authority = new Uri(addresses[0]).GetLeftPart(UriPartial.Authority);
        var same = addresses.Where(address => new Uri(address).GetLeftPart(UriPartial.Authority) == authority).ToList();
        var prefix = same[0];
        foreach (var address in same.Skip(1))
        {
            var length = 0;
            while (length < prefix.Length && length < address.Length && prefix[length] == address[length]) length++;
            prefix = prefix[..length];
        }
        while (prefix.Length > authority.Length && !same.All(address => address.Length == prefix.Length || address[prefix.Length] is '/' or '?' or '#'))
            prefix = prefix[..Math.Max(authority.Length, prefix.LastIndexOf('/'))];
        if (loader.WebAddress is { } source && !string.Equals(new Uri(addresses[0]).Host, source.Host, StringComparison.OrdinalIgnoreCase))
            warnings.Add($"The service's address is on {new Uri(addresses[0]).Host}, not on {source.Host} where the WSDL came from. If requests cannot connect, change baseUrl in the collection's variables.");
        return prefix.TrimEnd('/');
    }

    private static string UrlFor(string? address, string baseUrl)
    {
        if (address is null) return "{{baseUrl}}";
        return address.StartsWith(baseUrl, StringComparison.Ordinal) && (address.Length == baseUrl.Length || address[baseUrl.Length] is '/' or '?' or '#')
            ? "{{baseUrl}}" + address[baseUrl.Length..] : address;
    }

    private static string CollectionName(Definitions wsdl, XElement root, string location)
    {
        var services = wsdl.Services.Select(service => ((string?)service.Attribute("name"))?.Trim()).OfType<string>().Where(name => name.Length > 0).ToList();
        if (services.Count == 1) return services[0];
        if (((string?)root.Attribute("name"))?.Trim() is { Length: > 0 } name) return name;
        if (services.Count > 0) return services[0];
        var path = Uri.TryCreate(location, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" ? address.AbsolutePath : location;
        return Path.GetFileNameWithoutExtension(path) is { Length: > 0 } file ? file : "Imported service";
    }

    /// <summary>The <c>wsdl:documentation</c> of an element, each line trimmed; null when it has none.</summary>
    private static string? Documentation(XElement? node)
    {
        var text = node?.Element(Wsdl + "documentation")?.Value;
        if (string.IsNullOrWhiteSpace(text)) return null;
        return string.Join("\n", text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.Trim())).Trim();
    }

    private static string Count(int count, string one, string many) => count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? one : many);

    /// <summary>"A, B and C", at most five names and a count of the rest.</summary>
    private static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        <= 5 => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        _ => string.Join(", ", names.Take(5)) + $" and {names.Count - 5} more",
    };

    /// <summary>The messages, port types, bindings and services of the WSDL and the WSDLs it imports, by qualified name.</summary>
    private sealed class Definitions
    {
        public Definitions(IEnumerable<XElement> all)
        {
            foreach (var definitions in all)
            {
                var target = (string?)definitions.Attribute("targetNamespace") ?? "";
                foreach (var child in definitions.Elements())
                {
                    if (child.Name == Wsdl + "service")
                    {
                        Services.Add(child);
                        continue;
                    }
                    var table = child.Name == Wsdl + "message" ? Messages : child.Name == Wsdl + "portType" ? PortTypes : child.Name == Wsdl + "binding" ? Bindings : null;
                    if (table is not null && ApiWsdlSchemas.Name((string?)child.Attribute("name"), target) is { } name) table.TryAdd(name, child);
                }
            }
        }

        public Dictionary<XName, XElement> Messages { get; } = [];
        public Dictionary<XName, XElement> PortTypes { get; } = [];
        public Dictionary<XName, XElement> Bindings { get; } = [];
        public List<XElement> Services { get; } = [];

        /// <summary>What the qualified name in an attribute of <paramref name="at"/> names in <paramref name="table"/>.</summary>
        public XElement? Find(Dictionary<XName, XElement> table, XElement at, string attribute) =>
            ApiWsdlSchemas.Resolve(at, (string?)at.Attribute(attribute)) is { } name && table.TryGetValue(name, out var found) ? found : null;

        /// <summary>The port type's operation a binding operation describes, told apart by its input's name when it is overloaded.</summary>
        public XElement? Operation(XElement binding, XElement operation)
        {
            var name = (string?)operation.Attribute("name");
            var inputName = (string?)operation.Element(Wsdl + "input")?.Attribute("name");
            var candidates = Find(PortTypes, binding, "type")?.Elements(Wsdl + "operation").Where(candidate => (string?)candidate.Attribute("name") == name).ToList() ?? [];
            return candidates.FirstOrDefault(candidate => inputName is null || (string?)candidate.Element(Wsdl + "input")?.Attribute("name") == inputName) ?? candidates.FirstOrDefault();
        }
    }
}
