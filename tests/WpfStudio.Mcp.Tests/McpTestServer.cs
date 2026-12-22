using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace WpfStudio.Mcp.Tests;

/// <summary>A server on a free loopback port, and clients for it.</summary>
internal sealed class McpTestServer : IAsyncDisposable
{
    public const string Token = "test-token-0123456789-abcdefghijklmnopqrstuvwxyz";
    private readonly List<McpClient> _clients = [];

    private McpTestServer(StudioMcpServer server, string directory, McpActivityLog activity) => (Server, Directory, Activity) = (server, directory, activity);

    public StudioMcpServer Server { get; }
    public string Directory { get; }
    public McpActivityLog Activity { get; }

    public static async Task<McpTestServer> StartAsync(IEnumerable<IMcpToolProvider> providers, bool allowControl = true, bool allowLaunch = false, bool allowBuild = false, bool allowSave = false)
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfstudio-mcp-tests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        var activity = new McpActivityLog();
        // Another process can take a port between finding it free and listening on it; a second try settles that.
        for (int attempt = 0; ; attempt++)
        {
            var options = new StudioMcpOptions { Port = FreePort(), Token = Token, Version = "1.2.3", AllowControl = allowControl, AllowLaunch = allowLaunch, AllowBuild = allowBuild, AllowSaveDocuments = allowSave, TraceDirectory = directory };
            try
            {
                return new(await StudioMcpServer.StartAsync(options, providers, activity), directory, activity);
            }
            catch (InvalidOperationException) when (attempt < 3) { }
        }
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async Task<McpClient> ConnectAsync(string? token = Token)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = Server.Endpoint,
            AdditionalHeaders = token is null ? null : new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
        });
        var client = await McpClient.CreateAsync(transport, new McpClientOptions { ClientInfo = new Implementation { Name = "test-agent", Version = "9.9" } });
        _clients.Add(client);
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        await Server.DisposeAsync();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal static class McpClientExtensions
{
    /// <summary>Calls a tool that is expected to succeed and returns its structured result.</summary>
    public static async Task<JsonElement> CallAsync(this McpClient client, string tool, object? arguments = null, IProgress<ModelContextProtocol.ProgressNotificationValue>? progress = null)
    {
        var result = await client.CallToolAsync(tool, Arguments(arguments), progress);
        Assert.False(result.IsError == true, $"{tool} failed: {Text(result)}");
        var structured = result.StructuredContent ?? throw new Xunit.Sdk.XunitException(tool + " returned no structured content.");
        // Clients that do not read structured content get the same data as text.
        Assert.Equal(JsonSerializer.Serialize(structured), JsonSerializer.Serialize(JsonDocument.Parse(Text(result)).RootElement));
        // A client may hold the result against the schema the tool advertised, so every result is held against it here.
        if (!Schemas.TryGetValue(client, out var schemas))
        {
            schemas = (await client.ListToolsAsync()).ToDictionary(t => t.Name, t => t.ProtocolTool.OutputSchema);
            // Calls made together each find nothing cached and each ask; the lists are the same, so whichever is first stays.
            Schemas.TryAdd(client, schemas);
        }
        Conforms(structured, schemas[tool] ?? throw new Xunit.Sdk.XunitException(tool + " has no output schema."), tool);
        // Numbers are rounded for the reader: nothing like 600.9835361242294. A version (4.8.4718.0) is not a number.
        Assert.DoesNotMatch(@"(?<![\d.])\d+\.\d{4,}(?![\d.])", structured.GetRawText());
        return structured;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<McpClient, Dictionary<string, JsonElement?>> Schemas = [];

    /// <summary>The part of JSON Schema the tools' schemas use: types, required and declared properties, items, enums.</summary>
    private static void Conforms(JsonElement value, JsonElement schema, string path)
    {
        if (schema.TryGetProperty("type", out var type))
        {
            string[] allowed = type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray().Select(t => t.GetString()!)] : [type.GetString()!];
            Assert.True(allowed.Any(t => t switch
            {
                "object" => value.ValueKind == JsonValueKind.Object,
                "array" => value.ValueKind == JsonValueKind.Array,
                "string" => value.ValueKind == JsonValueKind.String,
                "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
                "number" => value.ValueKind == JsonValueKind.Number,
                "null" => value.ValueKind == JsonValueKind.Null,
                _ => false,
            }), $"{path} is {value.GetRawText()}, but its schema allows {string.Join(" or ", allowed)}.");
        }
        if (schema.TryGetProperty("enum", out var values) && value.ValueKind == JsonValueKind.String)
            Assert.Contains(value.GetString(), values.EnumerateArray().Select(v => v.GetString()));
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray()) Assert.True(value.TryGetProperty(name.GetString()!, out _), $"{path} lacks the required {name}.");
            schema.TryGetProperty("properties", out var properties);
            foreach (var property in value.EnumerateObject())
            {
                if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(property.Name, out var declared)) Conforms(property.Value, declared, path + "." + property.Name);
                else if (schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.Object) Conforms(property.Value, additional, path + "." + property.Name);
                else Assert.Fail($"{path}.{property.Name} is not in the schema.");
            }
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            int index = 0;
            foreach (var item in value.EnumerateArray()) Conforms(item, items, $"{path}[{index++}]");
        }
    }

    /// <summary>Calls a tool that is expected to refuse, and returns what it told the model.</summary>
    public static async Task<string> FailAsync(this McpClient client, string tool, object? arguments = null)
    {
        var result = await client.CallToolAsync(tool, Arguments(arguments));
        Assert.True(result.IsError, $"{tool} was expected to fail but answered: {Text(result)}");
        return Text(result);
    }

    public static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    private static Dictionary<string, object?>? Arguments(object? arguments) => arguments is null ? null
        : arguments.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(arguments));

    public static string Str(this JsonElement element, string name) => element.GetProperty(name).GetString()!;
    public static double Num(this JsonElement element, string name) => element.GetProperty(name).GetDouble();
    public static IEnumerable<JsonElement> Items(this JsonElement element, string name) => element.GetProperty(name).EnumerateArray();
}
