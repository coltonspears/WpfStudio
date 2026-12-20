namespace WpfStudio.Api.Models;

/// <summary>
/// What a gRPC request needs besides its address, metadata (the headers) and message (the body): the .proto files or
/// server reflection that describe the service, and the method it calls.
/// </summary>
public sealed class GrpcRequestSettings
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    /// <summary>The .proto files that describe the service. Saved relative to the collection's folder when they are inside it.</summary>
    public List<string> ProtoFiles { get; set; } = [];
    /// <summary>Folders their imports are looked up in, besides each file's own folder.</summary>
    public List<string> ImportFolders { get; set; } = [];
    /// <summary>Ask the server for its descriptors (gRPC server reflection) instead of reading .proto files.</summary>
    public bool UseReflection { get; set; }
    /// <summary>The service's full name, such as <c>shop.Orders</c>.</summary>
    public string Service { get; set; } = "";
    /// <summary>The method's name within the service, such as <c>GetOrder</c>.</summary>
    public string Method { get; set; } = "";
    /// <summary>Seconds the server is given to answer, sent as <c>grpc-timeout</c>; null for no deadline.</summary>
    public double? DeadlineSeconds { get; set; }
}
