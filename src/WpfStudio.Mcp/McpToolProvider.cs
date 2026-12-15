using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp;

/// <summary>Marks what a tool method needs. A method without it only reads.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class McpToolAccessAttribute(McpAccess access) : Attribute
{
    public McpAccess Access { get; } = access;
}

/// <summary>One tool and the access it needs to be offered at all.</summary>
public sealed record StudioMcpTool(McpServerTool Tool, McpAccess Access);

/// <summary>
/// A feature's tools. This is how the IDE grows what agents can do: a feature registers one provider, and the server
/// offers its tools, lists it in the settings and adds its guidance to the instructions clients receive.
/// </summary>
public interface IMcpToolProvider
{
    /// <summary>A short stable identifier, such as <c>tracing</c>.</summary>
    string Id { get; }
    string Title { get; }
    /// <summary>One sentence for the settings page: what an agent can do with these tools.</summary>
    string Summary { get; }
    /// <summary>How the tools are meant to be used together, for the model reading them. Null when the descriptions say it all.</summary>
    string? Instructions { get; }
    IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options);
}

public static class StudioMcpTools
{
    /// <summary>
    /// Results are read by a model, token by token: no nulls, enum values as words, and names in the camelCase the
    /// protocol itself uses.
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = CreateSerializerOptions();

    /// <summary>
    /// Every public method of <paramref name="target"/> marked <see cref="McpServerToolAttribute"/> becomes a tool. Its
    /// name, title and hints come from that attribute, its description and its parameters' from <see cref="DescriptionAttribute"/>.
    /// </summary>
    public static IReadOnlyList<StudioMcpTool> FromObject(object target)
    {
        var tools = new List<StudioMcpTool>();
        foreach (var method in target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).OrderBy(m => m.MetadataToken))
        {
            if (method.GetCustomAttribute<McpServerToolAttribute>() is null) continue;
            var tool = McpServerTool.Create(method, target, new McpServerToolCreateOptions { SerializerOptions = SerializerOptions });
            tools.Add(new(tool, method.GetCustomAttribute<McpToolAccessAttribute>()?.Access ?? McpAccess.Read));
        }
        return tools;
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // .NET names are full of angle brackets and plus signs. The default encoder writes each as a six-character
            // escape, which a model then reads as part of the name. Nothing here is ever pasted into HTML.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        // First in the list: the protocol's own options already carry an enum converter, and the first that fits wins.
        options.Converters.Insert(0, new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        options.MakeReadOnly();
        return options;
    }
}
