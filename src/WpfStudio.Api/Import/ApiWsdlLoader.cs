using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Api.Import;

/// <summary>How far a WSDL import reaches: how many imports deep, how much it reads in all, and how large a sample body grows.</summary>
public sealed record ApiWsdlLimits
{
    public static ApiWsdlLimits Default { get; } = new();
    /// <summary>Imports followed from the WSDL: the schemas it imports are at depth 1, the ones they import at 2, and so on.</summary>
    public int MaxImportDepth { get; init; } = 8;
    /// <summary>What every imported WSDL and schema may hold together, in bytes; the WSDL itself is not counted.</summary>
    public long MaxImportBytes { get; init; } = 16 * 1024 * 1024;
    /// <summary>How many elements deep a sample body goes before the rest is left out with a comment.</summary>
    public int MaxSampleDepth { get; init; } = 12;
    /// <summary>Elements in one sample body; past this the rest is left out with a comment.</summary>
    public int MaxSampleElements { get; init; } = 2000;
}

/// <summary>An import found in a WSDL or schema and not read yet: where it points, as resolved and as written.</summary>
internal sealed record ApiWsdlPending(Uri Address, string Written, int Depth, string? ChameleonNamespace);

/// <summary>
/// Reads a WSDL and collects the documents it is made of: its own <c>wsdl:definitions</c>, the WSDLs it imports with
/// <c>wsdl:import</c>, and every schema, inline or brought in with <c>xsd:import</c> and <c>xsd:include</c>. It reads
/// nothing itself: <see cref="Next"/> hands out the imports that pass the rules, the caller reads each and gives it to
/// <see cref="Accept(ApiWsdlPending, string)"/>, so the same rules hold whether a file or an address is read, and
/// whether the caller reads synchronously or not. The rules: relative addresses resolve against the document that
/// names them; a WSDL from an address imports only from that host, and a WSDL from a file only from files on the
/// same computer; there is a depth cap and a total size cap. XML is read with DTDs prohibited and no resolver, so
/// nothing in a document can make the reader fetch anything.
/// </summary>
internal sealed class ApiWsdlLoader
{
    internal const string WsdlNamespace = "http://schemas.xmlsoap.org/wsdl/";
    internal const string Wsdl20Namespace = "http://www.w3.org/ns/wsdl";
    internal const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";
    private static readonly XNamespace Wsdl = WsdlNamespace;
    private static readonly XNamespace Xsd = SchemaNamespace;
    private static readonly XmlReaderSettings Safe = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreProcessingInstructions = true };

    private readonly ApiWsdlLimits _limits;
    private readonly Uri? _root;
    private readonly Queue<ApiWsdlPending> _pending = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private long _read;

    /// <summary>Reads the WSDL itself. Throws <see cref="FormatException"/> when it is not WSDL 1.1, saying why and where.</summary>
    /// <param name="location">The file path or http(s) address it came from; relative imports resolve against it.</param>
    public ApiWsdlLoader(string text, string location, ApiWsdlLimits limits)
    {
        _limits = limits;
        _root = RootAddress(location);
        var document = ParseWsdl(text);
        Documents.Add(document);
        if (_root is not null) _seen.Add(_root.AbsoluteUri);
        AddDocument(document.Root!, _root, 0);
    }

    /// <summary>Every document read, the WSDL itself first.</summary>
    public List<XDocument> Documents { get; } = [];
    /// <summary>The <c>wsdl:definitions</c> of the WSDL and of the WSDLs it imports.</summary>
    public List<XElement> Definitions { get; } = [];
    /// <summary>Every schema read, with the namespace an included schema without its own takes from the one including it.</summary>
    public List<(XElement Schema, string? ChameleonNamespace)> Schemas { get; } = [];
    /// <summary>Imports not read, each as "where (why)".</summary>
    public List<string> Skipped { get; } = [];
    /// <summary>The WSDL came from an http or https address, as opposed to a file.</summary>
    public bool FromWeb => _root is { Scheme: "http" or "https" };
    /// <summary>The address the WSDL came from, when it came from one.</summary>
    public Uri? WebAddress => FromWeb ? _root : null;
    /// <summary>Bytes the imports may still take before the total cap.</summary>
    public long Room => _limits.MaxImportBytes - _read;

    /// <summary>The next import to read, or null when none is left. Imports the rules refuse are noted in <see cref="Skipped"/> on the way.</summary>
    public ApiWsdlPending? Next()
    {
        while (_pending.TryDequeue(out var pending))
        {
            if (!_seen.Add(pending.Address.AbsoluteUri)) continue;
            if (pending.Depth > _limits.MaxImportDepth)
            {
                Skip(pending, $"more than {_limits.MaxImportDepth} imports deep");
                continue;
            }
            if (Refusal(pending.Address) is { } reason)
            {
                Skip(pending, reason);
                continue;
            }
            return pending;
        }
        return null;
    }

    public void Skip(ApiWsdlPending pending, string reason) => Skipped.Add($"{pending.Written} ({reason})");

    /// <summary>Why an import of this size is not read, or null when it fits under the total cap.</summary>
    public string? TooLarge(long bytes) => bytes > Room ? $"it would take what the import reads past {Size(_limits.MaxImportBytes)}" : null;

    private static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes} bytes";

    /// <summary>Takes in an import that was fetched as text.</summary>
    public void Accept(ApiWsdlPending pending, string text) => Accept(pending, Encoding.UTF8.GetByteCount(text), () => Reader(Xml(text, out var linesBefore), linesBefore));

    /// <summary>Takes in an import read from a file; the reader honours its encoding declaration.</summary>
    public void Accept(ApiWsdlPending pending, byte[] bytes) => Accept(pending, bytes.LongLength, () => XmlReader.Create(new MemoryStream(bytes, writable: false), Safe));

    private void Accept(ApiWsdlPending pending, long size, Func<XmlReader> open)
    {
        if (TooLarge(size) is { } tooLarge)
        {
            Skip(pending, tooLarge);
            return;
        }
        _read += size;
        XDocument document;
        try
        {
            using var reader = open();
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException exception)
        {
            Skip(pending, "not well-formed XML: " + exception.Message);
            return;
        }
        var root = document.Root!;
        if (root.Name != Wsdl + "definitions" && root.Name != Xsd + "schema")
        {
            Skip(pending, $"neither a WSDL nor a schema: its root element is <{root.Name.LocalName}>");
            return;
        }
        Documents.Add(document);
        AddDocument(root, pending.Address, pending.Depth, pending.ChameleonNamespace);
    }

    private void AddDocument(XElement root, Uri? address, int depth, string? chameleon = null)
    {
        if (root.Name == Xsd + "schema")
        {
            AddSchema(root, chameleon, address, depth);
            return;
        }
        Definitions.Add(root);
        foreach (var import in root.Elements(Wsdl + "import")) Enqueue((string?)import.Attribute("location"), address, depth + 1, null);
        foreach (var schema in root.Elements(Wsdl + "types").Elements(Xsd + "schema")) AddSchema(schema, null, address, depth);
    }

    private void AddSchema(XElement schema, string? chameleon, Uri? address, int depth)
    {
        Schemas.Add((schema, chameleon));
        var target = (string?)schema.Attribute("targetNamespace") ?? chameleon;
        foreach (var child in schema.Elements())
        {
            // An import brings another namespace; an include or redefine brings more of this one, even to a schema that names none.
            if (child.Name == Xsd + "import") Enqueue((string?)child.Attribute("schemaLocation"), address, depth + 1, null);
            else if (child.Name == Xsd + "include" || child.Name == Xsd + "redefine") Enqueue((string?)child.Attribute("schemaLocation"), address, depth + 1, target);
        }
    }

    private void Enqueue(string? written, Uri? from, int depth, string? chameleon)
    {
        // An import by namespace alone expects the schema among those already read.
        if (string.IsNullOrWhiteSpace(written)) return;
        written = written.Trim();
        Uri? address = null;
        if (from is not null) Uri.TryCreate(from, written, out address);
        else if (Uri.TryCreate(written, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" or "file") address = absolute;
        if (address is null)
        {
            Skipped.Add($"{written} ({(from is null ? "the WSDL's own location is not known, so where it points cannot be worked out" : "not an address or a path")})");
            return;
        }
        if (address.Scheme is "http" or "https" && address.Fragment.Length > 0 && Uri.TryCreate(address.GetLeftPart(UriPartial.Query), UriKind.Absolute, out var whole)) address = whole;
        _pending.Enqueue(new ApiWsdlPending(address, written, depth, chameleon));
    }

    /// <summary>Why an import may not be read, or null when it may.</summary>
    private string? Refusal(Uri address)
    {
        if (_root is null) return "the WSDL's own location is not known, so nothing is fetched for it";
        if (_root.IsFile)
        {
            // A share on another computer counts as another host: reading it sends this Windows user's credentials there.
            if (!address.IsFile) return "a WSDL read from a file imports only files, never addresses";
            return string.Equals(address.Host, _root.Host, StringComparison.OrdinalIgnoreCase) ? null : "the file is on another computer";
        }
        return address.Scheme is "http" or "https" && string.Equals(address.IdnHost, _root.IdnHost, StringComparison.OrdinalIgnoreCase)
            ? null : $"not on {_root.Host}, where the WSDL came from";
    }

    private static Uri? RootAddress(string location)
    {
        if (Uri.TryCreate(location, UriKind.Absolute, out var web) && web.Scheme is "http" or "https") return web;
        try
        {
            return Path.IsPathFullyQualified(location) ? new Uri(Path.GetFullPath(location)) : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>The WSDL as XML, or a <see cref="FormatException"/> that says what is wrong and on which line.</summary>
    private static XDocument ParseWsdl(string text)
    {
        XDocument document;
        var xml = Xml(text, out var linesBefore);
        try
        {
            using var reader = Reader(xml, linesBefore);
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException exception) when (xml.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) is var doctype and >= 0)
        {
            // The reader refuses a DTD without saying where it is.
            var line = 1 + linesBefore + xml.AsSpan(0, doctype).Count('\n');
            throw new FormatException($"This file declares a DTD (<!DOCTYPE …> on line {line}), which is never read, for safety. Remove the DOCTYPE and import it again.", exception);
        }
        catch (XmlException exception)
        {
            throw new FormatException("This is not well-formed XML, so it cannot be read as a WSDL: " + exception.Message, exception);
        }
        var root = document.Root!;
        if (root.Name.NamespaceName == Wsdl20Namespace)
            throw new FormatException("This is a WSDL 2.0 description, which the API client does not read: it reads WSDL 1.1. Most services publish WSDL 1.1 too; for WCF and ASMX services it is at the address ending in ?wsdl or ?singleWsdl.");
        if (root.Name == Xsd + "schema")
            throw new FormatException("This is an XML schema (XSD), not a WSDL. Import the WSDL that uses it: its schemas are read from there.");
        if (root.Name != Wsdl + "definitions")
            throw new FormatException($"This XML is not a WSDL: its root element, on line {Line(root)}, is <{root.Name.LocalName}>{(root.Name.NamespaceName.Length > 0 ? " in the namespace " + root.Name.NamespaceName : "")}, where a WSDL 1.1 document has <definitions> in the namespace {WsdlNamespace}.");
        return document;
    }

    /// <summary>
    /// The XML in <paramref name="text"/>. A byte order mark or a blank line before the XML declaration is an error to the
    /// reader, though not to anyone reading the file, so they are taken off, and <paramref name="linesBefore"/> says how
    /// many lines that was.
    /// </summary>
    private static string Xml(string text, out int linesBefore)
    {
        var xml = text.TrimStart('\uFEFF').TrimStart();
        linesBefore = text.AsSpan(0, text.Length - xml.Length).Count('\n');
        return xml;
    }

    /// <summary>A safe reader that counts the lines taken off before the XML, so the line numbers in errors are the file's.</summary>
    private static XmlReader Reader(string xml, int linesBefore)
    {
        var settings = Safe.Clone();
        settings.LineNumberOffset = linesBefore;
        return XmlReader.Create(new StringReader(xml), settings);
    }

    internal static int Line(XObject node) => node is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;
}
