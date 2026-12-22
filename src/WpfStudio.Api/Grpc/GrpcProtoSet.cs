using System.Text;
using Google.Protobuf.Reflection;

namespace WpfStudio.Api.Grpc;

/// <summary>
/// The services, methods and message types described by a set of .proto files, or by the file descriptors a server
/// returned through reflection. Built once, then only read, so it can be shared between threads.
/// </summary>
public sealed class GrpcProtoSet
{
    private readonly Dictionary<string, GrpcMessageType> _messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GrpcEnumType> _enums = new(StringComparer.Ordinal);

    private GrpcProtoSet() { }

    public IReadOnlyList<GrpcService> Services { get; private set; } = [];
    public IReadOnlyCollection<GrpcMessageType> MessageTypes => _messages.Values;
    /// <summary>The names of the files the descriptors came from, the imported ones included.</summary>
    public IReadOnlyList<string> Files { get; private set; } = [];

    public GrpcMessageType? FindMessage(string fullName) => _messages.GetValueOrDefault(fullName.TrimStart('.'));
    public GrpcEnumType? FindEnum(string fullName) => _enums.GetValueOrDefault(fullName.TrimStart('.'));
    public GrpcService? FindService(string fullName) => Services.FirstOrDefault(service => service.FullName == fullName);
    public GrpcMethod? FindMethod(string service, string method) => FindService(service)?.Method(method);

    /// <summary>
    /// Reads .proto files. Imports are looked up in <paramref name="importFolders"/> and in each file's own folder;
    /// the well-known types (<c>google/protobuf/*.proto</c>) are built in. Reads files, so call it off the UI thread.
    /// </summary>
    /// <exception cref="GrpcDescriptorException">A file is missing or has errors; <see cref="GrpcDescriptorException.Errors"/> says where.</exception>
    public static GrpcProtoSet Load(IEnumerable<string> protoFiles, IEnumerable<string>? importFolders = null)
    {
        var files = protoFiles.Where(path => path.Trim().Length > 0).Select(path => Path.GetFullPath(path.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) throw new GrpcDescriptorException("Add the .proto file that describes the service, or use server reflection.");
        var folders = (importFolders ?? []).Where(path => path.Trim().Length > 0).Select(path => Path.GetFullPath(path.Trim())).ToList();
        var missing = files.Where(path => !File.Exists(path)).Select(path => new GrpcProtoError(path, 0, 0, "The file could not be found. It may have been moved or renamed.")).ToList();
        missing.AddRange(folders.Where(path => !Directory.Exists(path)).Select(path => new GrpcProtoError(path, 0, 0, "The import folder could not be found.")));
        if (missing.Count > 0) throw new GrpcDescriptorException(Describe(missing), missing);

        var set = new FileDescriptorSet();
        foreach (var folder in folders) set.AddImportPath(folder);
        var names = new List<(string Name, string Path)>();
        foreach (var file in files)
        {
            // A file under an import folder is named relative to it, as protoc does with -I, so its own imports resolve the same way.
            var root = folders.FirstOrDefault(folder => IsUnder(file, folder));
            if (root is null)
            {
                root = Path.GetDirectoryName(file)!;
                set.AddImportPath(root);
            }
            names.Add((Path.GetRelativePath(root, file).Replace('\\', '/'), file));
        }
        foreach (var (name, path) in names)
        {
            if (!set.Add(name, includeInOutput: true)) throw new GrpcDescriptorException(Describe([new GrpcProtoError(path, 0, 0, "The file could not be read.")]));
        }
        set.Process();
        var errors = set.GetErrors().Where(error => error.IsError)
            .Select(error => new GrpcProtoError(PathOf(error.File, names, folders), error.LineNumber, error.ColumnNumber, error.Message)).ToList();
        if (errors.Count > 0) throw new GrpcDescriptorException(Describe(errors), errors);
        return Build(set.Files);
    }

    /// <summary>Builds the set from serialized <c>FileDescriptorProto</c> messages, as server reflection returns them.</summary>
    /// <exception cref="GrpcDescriptorException">A descriptor could not be read, or refers to a type none describes.</exception>
    public static GrpcProtoSet FromFileDescriptors(IEnumerable<byte[]> descriptors)
    {
        var files = new List<FileDescriptorProto>();
        foreach (var bytes in descriptors)
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                files.Add(FileDescriptorSet.Serializer.Deserialize<FileDescriptorProto>(stream));
            }
            catch (Exception exception) when (exception is ProtoBuf.ProtoException or EndOfStreamException or InvalidOperationException or ArgumentException)
            {
                throw new GrpcDescriptorException("The server returned a file descriptor that could not be read: " + exception.Message, exception);
            }
        }
        // The same file can arrive once for each symbol asked about.
        return Build(files.GroupBy(file => file.Name, StringComparer.Ordinal).Select(group => group.First()).ToList());
    }

    /// <summary>A serialized file descriptor's name and the names of the files it imports.</summary>
    internal static (string Name, IReadOnlyList<string> Dependencies) NameAndDependencies(byte[] descriptor)
    {
        try
        {
            using var stream = new MemoryStream(descriptor, writable: false);
            var file = FileDescriptorSet.Serializer.Deserialize<FileDescriptorProto>(stream);
            return (file.Name, file.Dependencies.ToList());
        }
        catch (Exception exception) when (exception is ProtoBuf.ProtoException or EndOfStreamException or InvalidOperationException or ArgumentException)
        {
            throw new GrpcDescriptorException("The server returned a file descriptor that could not be read: " + exception.Message, exception);
        }
    }

    private static GrpcProtoSet Build(IReadOnlyList<FileDescriptorProto> files)
    {
        var set = new GrpcProtoSet { Files = files.Select(file => file.Name).ToList() };
        var pending = new List<(GrpcMessageType Type, DescriptorProto Proto, bool Proto3)>();
        foreach (var file in files)
        {
            var prefix = file.Package is { Length: > 0 } package ? package + "." : "";
            var proto3 = file.Syntax == "proto3";
            foreach (var type in file.EnumTypes) set.AddEnum(prefix, type);
            foreach (var type in file.MessageTypes) set.AddMessage(prefix, type, proto3, pending);
        }
        foreach (var (type, proto, proto3) in pending) set.AddFields(type, proto, proto3);
        var services = new List<GrpcService>();
        foreach (var file in files)
        {
            var prefix = file.Package is { Length: > 0 } package ? package + "." : "";
            foreach (var proto in file.Services)
            {
                var service = new GrpcService { FullName = prefix + proto.Name };
                foreach (var method in proto.Methods)
                {
                    service.Methods.Add(new GrpcMethod
                    {
                        Name = method.Name,
                        Service = service,
                        Input = set.FindMessage(method.InputType) ?? throw Unknown(method.InputType, service.FullName + "." + method.Name),
                        Output = set.FindMessage(method.OutputType) ?? throw Unknown(method.OutputType, service.FullName + "." + method.Name),
                        ClientStreaming = method.ClientStreaming,
                        ServerStreaming = method.ServerStreaming,
                    });
                }
                services.Add(service);
            }
        }
        set.Services = services;
        return set;
    }

    private void AddEnum(string prefix, EnumDescriptorProto proto)
    {
        var type = new GrpcEnumType { FullName = prefix + proto.Name };
        foreach (var value in proto.Values) type.Values.Add(new GrpcEnumValue(value.Name, value.Number));
        _enums[type.FullName] = type;
    }

    private void AddMessage(string prefix, DescriptorProto proto, bool proto3, List<(GrpcMessageType, DescriptorProto, bool)> pending)
    {
        var type = new GrpcMessageType { FullName = prefix + proto.Name, IsMapEntry = proto.Options?.MapEntry == true };
        _messages[type.FullName] = type;
        pending.Add((type, proto, proto3));
        foreach (var nested in proto.EnumTypes) AddEnum(type.FullName + ".", nested);
        foreach (var nested in proto.NestedTypes) AddMessage(type.FullName + ".", nested, proto3, pending);
    }

    private void AddFields(GrpcMessageType type, DescriptorProto proto, bool proto3)
    {
        foreach (var oneof in proto.OneofDecls) type.Oneofs.Add(oneof.Name);
        // A proto3 optional field sits alone in a synthetic oneof; only the others are real.
        var real = new HashSet<int>(proto.Fields.Where(field => field.ShouldSerializeOneofIndex() && !field.Proto3Optional).Select(field => field.OneofIndex));
        foreach (var field in proto.Fields)
        {
            var kind = (GrpcFieldType)(int)field.type;
            var repeated = field.label == FieldDescriptorProto.Label.LabelRepeated;
            var oneof = field.ShouldSerializeOneofIndex() && real.Contains(field.OneofIndex) && field.OneofIndex < proto.OneofDecls.Count ? proto.OneofDecls[field.OneofIndex].Name : null;
            var scalar = kind is not (GrpcFieldType.String or GrpcFieldType.Bytes or GrpcFieldType.Message or GrpcFieldType.Group);
            var packed = field.Options is { } options && options.ShouldSerializePacked() ? options.Packed : proto3;
            var built = new GrpcField
            {
                Name = field.Name,
                JsonName = field.JsonName is { Length: > 0 } json ? json : JsonNameOf(field.Name),
                Number = field.Number,
                Type = kind,
                IsRepeated = repeated,
                IsRequired = field.label == FieldDescriptorProto.Label.LabelRequired,
                HasPresence = !repeated && (kind is GrpcFieldType.Message or GrpcFieldType.Group || oneof is not null || field.Proto3Optional || !proto3),
                Oneof = oneof,
                DefaultValue = field.ShouldSerializeDefaultValue() ? field.DefaultValue : null,
                IsPacked = repeated && scalar && packed,
                TypeName = field.TypeName?.TrimStart('.') ?? "",
            };
            if (kind is GrpcFieldType.Message or GrpcFieldType.Group) built.MessageType = FindMessage(built.TypeName) ?? throw Unknown(built.TypeName, type.FullName + "." + field.Name);
            if (kind == GrpcFieldType.Enum) built.EnumType = FindEnum(built.TypeName) ?? throw Unknown(built.TypeName, type.FullName + "." + field.Name);
            type.Fields.Add(built);
        }
    }

    private static GrpcDescriptorException Unknown(string typeName, string usedBy) =>
        new($"The type {typeName.TrimStart('.')}, used by {usedBy}, is not described by any of the files. Add the .proto file that declares it, or the folder it is imported from.");

    /// <summary>The JSON name protoc gives a field: underscores dropped and the letter after each one capitalized.</summary>
    public static string JsonNameOf(string name)
    {
        var builder = new StringBuilder(name.Length);
        var upper = false;
        foreach (var c in name)
        {
            if (c == '_')
            {
                upper = true;
                continue;
            }
            builder.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return builder.ToString();
    }

    /// <summary>The errors as lines a person can act on: file, line and what is wrong.</summary>
    public static string Describe(IReadOnlyList<GrpcProtoError> errors) =>
        (errors.Count == 1 ? "The .proto file has a problem: " : $"The .proto files have {errors.Count} problems: ") + string.Join(Environment.NewLine, errors.Take(20));

    private static bool IsUnder(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return relative != path && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static string PathOf(string name, List<(string Name, string Path)> added, List<string> folders)
    {
        if (added.FirstOrDefault(entry => entry.Name == name) is { Path: { } path }) return path;
        foreach (var folder in folders.Concat(added.Select(entry => Path.GetDirectoryName(entry.Path)!)))
        {
            var candidate = Path.Combine(folder, name);
            if (File.Exists(candidate)) return candidate;
        }
        return name;
    }
}
