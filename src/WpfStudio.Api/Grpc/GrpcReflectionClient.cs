using System.Text;

namespace WpfStudio.Api.Grpc;

/// <summary>
/// Reads a server's services and message types through gRPC server reflection: <c>grpc.reflection.v1</c>, or
/// <c>v1alpha</c> for servers that only offer the older name. Each question is one call carrying one request message,
/// whose replies are read until the server ends the call.
/// </summary>
public static class GrpcReflectionClient
{
    public const string V1Path = "/grpc.reflection.v1.ServerReflection/ServerReflectionInfo";
    public const string V1AlphaPath = "/grpc.reflection.v1alpha.ServerReflection/ServerReflectionInfo";
    private const int MaxFiles = 500;

    /// <summary>Sends one message to a method path and returns how the call ended and the messages that came back.</summary>
    public delegate Task<(GrpcStatus Status, IReadOnlyList<byte[]> Messages)> Call(string methodPath, byte[] message, CancellationToken cancellationToken);

    /// <summary>Lists the services and fetches the files that describe them and everything they import.</summary>
    /// <exception cref="GrpcDescriptorException">The server does not offer reflection, or answered with an error.</exception>
    public static async Task<GrpcProtoSet> LoadAsync(Call call, CancellationToken cancellationToken)
    {
        var path = V1Path;
        var (status, replies) = await call(path, Request(7, ""), cancellationToken).ConfigureAwait(false);
        if (status.Code == (int)GrpcStatusCode.Unimplemented)
        {
            path = V1AlphaPath;
            (status, replies) = await call(path, Request(7, ""), cancellationToken).ConfigureAwait(false);
        }
        if (status.Code == (int)GrpcStatusCode.Unimplemented)
            throw new GrpcDescriptorException("The server does not offer gRPC server reflection. Add its .proto files instead, or turn reflection on in the server (in ASP.NET Core: AddGrpcReflection and MapGrpcReflectionService).");
        if (!status.IsOk) throw new GrpcDescriptorException($"Server reflection failed with {status.Text}{(status.Message.Length > 0 ? ": " + status.Message : ".")}");
        var services = new List<string>();
        foreach (var reply in replies) services.AddRange(ServiceNames(reply));
        services = services.Where(name => !name.StartsWith("grpc.reflection.", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        if (services.Count == 0) throw new GrpcDescriptorException("The server's reflection lists no services besides reflection itself.");

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var wanted = new Queue<string>();
        foreach (var service in services)
            await AskAsync(Request(4, service), "the service " + service).ConfigureAwait(false);
        while (wanted.TryDequeue(out var name))
        {
            if (files.ContainsKey(name)) continue;
            await AskAsync(Request(3, name), "the file " + name).ConfigureAwait(false);
        }
        return GrpcProtoSet.FromFileDescriptors(files.Values);

        async Task AskAsync(byte[] request, string what)
        {
            if (files.Count > MaxFiles) throw new GrpcDescriptorException($"The server's descriptors import more than {MaxFiles} files; load its .proto files instead.");
            var (answer, messages) = await call(path, request, cancellationToken).ConfigureAwait(false);
            if (!answer.IsOk) throw new GrpcDescriptorException($"Server reflection could not describe {what}: {answer.Text}{(answer.Message.Length > 0 ? " " + answer.Message : "")}");
            foreach (var message in messages)
            {
                var (descriptors, error) = Descriptors(message);
                if (error is not null) throw new GrpcDescriptorException($"Server reflection could not describe {what}: {error}");
                foreach (var bytes in descriptors)
                {
                    var (name, dependencies) = GrpcProtoSet.NameAndDependencies(bytes);
                    files.TryAdd(name, bytes);
                    foreach (var dependency in dependencies.Where(dependency => !files.ContainsKey(dependency))) wanted.Enqueue(dependency);
                }
            }
        }
    }

    /// <summary>A <c>ServerReflectionRequest</c> with one of its oneof members set: 3 file_by_filename, 4 file_containing_symbol, 7 list_services.</summary>
    internal static byte[] Request(int field, string value)
    {
        var writer = new GrpcWireWriter();
        writer.Tag(field, GrpcWireType.LengthDelimited);
        writer.Bytes(Encoding.UTF8.GetBytes(value));
        return writer.ToArray();
    }

    /// <summary>The names in a <c>ServerReflectionResponse</c>'s list_services_response (field 6).</summary>
    internal static List<string> ServiceNames(byte[] response)
    {
        var names = new List<string>();
        foreach (var list in Fields(response, 6))
            foreach (var service in Fields(list, 1))
                foreach (var name in Fields(service, 1)) names.Add(Encoding.UTF8.GetString(name));
        return names;
    }

    /// <summary>The file descriptors in a response's file_descriptor_response (field 4), or the text of its error_response (field 7).</summary>
    internal static (List<byte[]> Descriptors, string? Error) Descriptors(byte[] response)
    {
        foreach (var error in Fields(response, 7))
        {
            var reader = new GrpcWireReader(error);
            int code = 0;
            var text = "";
            while (!reader.AtEnd)
            {
                var (number, wire) = reader.Tag();
                if (number == 1 && wire == GrpcWireType.Varint) code = (int)reader.Varint();
                else if (number == 2 && wire == GrpcWireType.LengthDelimited) text = Encoding.UTF8.GetString(reader.LengthDelimited().Span);
                else reader.Skip(number, wire, 0);
            }
            return ([], $"{GrpcStatus.NameOf(code)} ({code}) {text}".Trim());
        }
        var descriptors = new List<byte[]>();
        foreach (var files in Fields(response, 4)) descriptors.AddRange(Fields(files, 1));
        return (descriptors, null);
    }

    private static List<byte[]> Fields(byte[] message, int wanted)
    {
        var found = new List<byte[]>();
        var reader = new GrpcWireReader(message);
        while (!reader.AtEnd)
        {
            var (number, wire) = reader.Tag();
            if (number == wanted && wire == GrpcWireType.LengthDelimited) found.Add(reader.LengthDelimited().ToArray());
            else reader.Skip(number, wire, 0);
        }
        return found;
    }
}
