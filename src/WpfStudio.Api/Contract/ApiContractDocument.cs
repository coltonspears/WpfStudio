using System.Text.Json.Nodes;
using WpfStudio.Api.Import;

namespace WpfStudio.Api.Contract;

/// <summary>One file of a description: the document it was read into, and where it lies, for the references it makes.</summary>
internal sealed class ApiContractFile(JsonNode root, string? path, int depth)
{
    public JsonNode Root { get; } = root;
    /// <summary>The full path; null for a description that was not read from a file, such as the copy kept with a collection.</summary>
    public string? Path { get; } = path;
    public string? Directory { get; } = path is null ? null : System.IO.Path.GetDirectoryName(path);
    /// <summary>How many references lead from the main file to this one: 0 for the main file.</summary>
    public int Depth { get; } = depth;
}

/// <summary>A place in a description, with the file it is in, so that a <c>$ref</c> found there is read against that file.</summary>
internal readonly record struct ApiContractNode(JsonNode? Node, ApiContractFile File)
{
    public JsonObject? Object => Node as JsonObject;
}

/// <summary>An operation the description documents: a method on a path template.</summary>
internal sealed class ApiContractOperation
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required ApiContractNode Node { get; init; }
    public required ApiContractOperationInfo Info { get; init; }
    public required IReadOnlyList<ApiContractSegment> Segments { get; init; }
}

/// <summary>
/// An OpenAPI 3.0 or 3.1 description, JSON or YAML, read with the reader the import uses. A <c>$ref</c> is followed within the
/// document and to other files next to it, in its folder or below, read up front with caps on their number, size and how deep
/// references lead; a reference to the network, to an absolute path or out of the folder is never followed, and says so.
/// </summary>
public sealed class ApiContractDocument
{
    /// <summary>The largest description read, in bytes.</summary>
    public const long MaxBytes = 16L * 1024 * 1024;
    /// <summary>The largest file a reference may lead to, in bytes.</summary>
    public const long MaxReferencedFileBytes = 4L * 1024 * 1024;
    /// <summary>How many other files references may lead to.</summary>
    public const int MaxReferencedFiles = 50;
    /// <summary>How many files deep references may lead from the description: it refers to a file, which refers to another, and so on.</summary>
    public const int MaxFileDepth = 8;
    /// <summary>How many <c>$ref</c> steps one lookup may take before it is taken for a loop.</summary>
    public const int MaxReferenceHops = 32;

    private static readonly string[] OperationMethods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];
    private readonly Dictionary<string, ApiContractFile> _files = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, string> _refused = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly List<string> _problems = [];
    private readonly List<ApiContractOperation> _operations = [];
    private readonly List<string> _servers = [];
    private readonly ApiContractFile _main;
    private readonly string? _folder;

    private ApiContractDocument(JsonNode root, string name, string? path)
    {
        if (root is not JsonObject obj) throw new FormatException("This is not an OpenAPI description: it is not an object with an 'openapi' field.");
        if (obj.Text("openapi") is not { } version)
            throw obj.Text("swagger") is { } swagger
                ? new FormatException($"This is a Swagger {swagger} description. The check reads OpenAPI 3.0 and 3.1; convert it first, for example with the Swagger Editor.")
                : new FormatException("This is not an OpenAPI description: it has no 'openapi' field.");
        if (!version.StartsWith("3.", StringComparison.Ordinal)) throw new FormatException($"This description says OpenAPI {version}. The check reads OpenAPI 3.0 and 3.1.");
        Name = name;
        FilePath = path;
        Version = "OpenAPI " + version;
        Is31 = !version.StartsWith("3.0", StringComparison.Ordinal);
        _main = new ApiContractFile(root, path, 0);
        _folder = _main.Directory;
        if (path is not null) _files[path] = _main;
        LoadReferencedFiles();
        ReadServers(obj);
        ReadOperations(obj);
    }

    /// <summary>The file name, or what stands for the description when it was not read from a file.</summary>
    public string Name { get; }
    public string? FilePath { get; }
    /// <summary>"OpenAPI 3.1.0".</summary>
    public string Version { get; }
    /// <summary>OpenAPI 3.1: type arrays, <c>const</c>, numeric exclusive bounds, and keywords beside a <c>$ref</c>; 3.0 has <c>nullable</c> instead.</summary>
    public bool Is31 { get; }
    public IReadOnlyList<ApiContractOperationInfo> Operations => [.. _operations.Select(operation => operation.Info)];
    /// <summary>The server addresses the description lists, with their variables at their defaults.</summary>
    public IReadOnlyList<string> Servers => _servers;
    /// <summary>What could not be read: references that were not followed, path items that are not objects.</summary>
    public IReadOnlyList<string> Problems => _problems;
    internal IReadOnlyList<ApiContractOperation> OperationList => _operations;

    /// <summary>Reads a description file and the files its references lead to. Throws <see cref="FormatException"/> or <see cref="IOException"/> with a sentence.</summary>
    public static Task<ApiContractDocument> LoadAsync(string path, CancellationToken cancellationToken = default) => Task.Run(() => Load(path), cancellationToken);

    public static ApiContractDocument Load(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var info = new FileInfo(full);
        if (!info.Exists) throw new FileNotFoundException($"{full} does not exist.", full);
        if (info.Length > MaxBytes) throw new FormatException($"{info.Name} is larger than {MaxBytes / (1024 * 1024)} MB.");
        return new ApiContractDocument(StructuredText.Parse(File.ReadAllText(full)), info.Name, full);
    }

    /// <summary>A description held as text, such as the copy kept with a collection. References to other files cannot be followed from it.</summary>
    public static ApiContractDocument Parse(string text, string name) => new(StructuredText.Parse(text), name, null);

    // ------------------------------------------------------------------ operations

    private void ReadServers(JsonObject root)
    {
        void Add(JsonArray? servers)
        {
            foreach (var server in (servers ?? []).OfType<JsonObject>())
            {
                if (server.Text("url") is not { Length: > 0 } url) continue;
                foreach (var (name, variable) in server.Object("variables") ?? [])
                    url = url.Replace("{" + name + "}", variable.Text("default") ?? "", StringComparison.Ordinal);
                if (!_servers.Contains(url, StringComparer.OrdinalIgnoreCase)) _servers.Add(url);
            }
        }
        Add(root.Array("servers"));
        foreach (var (_, pathNode) in root.Object("paths") ?? [])
        {
            if (Resolve(new ApiContractNode(pathNode, _main)).Node.Object is not { } pathItem) continue;
            Add(pathItem.Array("servers"));
            foreach (var method in OperationMethods) Add(pathItem.Object(method).Array("servers"));
        }
    }

    private void ReadOperations(JsonObject root)
    {
        foreach (var (template, pathNode) in root.Object("paths") ?? [])
        {
            var (resolved, problem) = Resolve(new ApiContractNode(pathNode, _main));
            if (problem is not null)
            {
                _problems.Add($"{template}: {problem}");
                continue;
            }
            if (resolved.Object is not { } pathItem) continue;
            foreach (var method in OperationMethods)
            {
                if (pathItem.Object(method) is not { } operation) continue;
                var info = new ApiContractOperationInfo(method.ToUpperInvariant(), template, operation.Text("operationId"), operation.Text("summary"), operation.Flag("deprecated"));
                _operations.Add(new ApiContractOperation
                {
                    Method = info.Method, Path = template, Info = info, Node = new ApiContractNode(operation, resolved.File), Segments = ApiContractSegment.Parse(template),
                });
            }
        }
    }

    // ------------------------------------------------------------------ references

    /// <summary>
    /// Follows a chain of <c>$ref</c> from a node to what it finally names, at most <see cref="MaxReferenceHops"/> steps. A node
    /// without one is returned as it is. The problem says why a reference could not be followed; the node is then the last one reached.
    /// </summary>
    internal (ApiContractNode Node, string? Problem) Resolve(ApiContractNode node)
    {
        for (var hops = 0; node.Object?.Text("$ref") is { } reference; hops++)
        {
            if (hops >= MaxReferenceHops) return (node, $"The $ref chain at '{reference}' is longer than {MaxReferenceHops} steps, so it is taken for a loop and not followed.");
            var (target, problem) = Follow(reference, node.File);
            if (problem is not null) return (node, problem);
            node = target;
        }
        return (node, null);
    }

    /// <summary>One step: what a reference names, read against the file it was found in.</summary>
    internal (ApiContractNode Node, string? Problem) Follow(string reference, ApiContractFile from)
    {
        var hash = reference.IndexOf('#', StringComparison.Ordinal);
        var file = hash < 0 ? reference : reference[..hash];
        var fragment = hash < 0 ? "" : reference[(hash + 1)..];
        var target = from;
        if (file.Length > 0)
        {
            var (path, refused) = Locate(file, from);
            if (refused is not null) return (default, $"'{reference}' is not followed: {refused}");
            if (!_files.TryGetValue(path!, out var loaded))
                return (default, $"'{reference}' is not followed: " + (_refused.TryGetValue(path!, out var why) ? why : "the file was not read."));
            target = loaded;
        }
        if (fragment.Length > 0 && !fragment.StartsWith('/')) return (default, $"'{reference}' names an anchor, which the check does not follow; use a JSON pointer such as #/components/schemas/Name.");
        var found = fragment.Length == 0 ? target.Root : JsonPointer.Resolve(target.Root, "#" + fragment);
        return found is null ? (default, $"'{reference}' names nothing in {(target.Path is null ? "the description" : System.IO.Path.GetFileName(target.Path))}.") : (new ApiContractNode(found, target), null);
    }

    /// <summary>The full path a reference's file part names, or why it may not be read: the network, an absolute path, or outside the description's folder.</summary>
    private (string? Path, string? Refused) Locate(string file, ApiContractFile from)
    {
        if (file.Contains("://", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal) || file.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return (null, "the check never reads from the network or from an address.");
        if (System.IO.Path.IsPathRooted(file)) return (null, "only files next to the description, named by a relative path, are read.");
        if (from.Directory is null || _folder is null) return (null, "the description was not read from a file, so the files beside it are not known.");
        string full;
        try
        {
            full = System.IO.Path.GetFullPath(System.IO.Path.Combine(from.Directory, Uri.UnescapeDataString(file)));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (null, "it is not a valid file path.");
        }
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var folder = System.IO.Path.TrimEndingDirectorySeparator(_folder) + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(folder, comparison)) return (null, "it lies outside the description's folder, and only files in that folder or below it are read.");
        return (full, null);
    }

    /// <summary>
    /// Reads every file the references lead to, breadth first, before anything is checked, so a check never waits on a file. Files past
    /// the caps are not read, and a reference to one says why.
    /// </summary>
    private void LoadReferencedFiles()
    {
        if (_folder is null)
        {
            if (ExternalReferences(_main.Root).Any()) _problems.Add("Some references name other files. The description was not read from a file, so they are not followed.");
            return;
        }
        var queue = new Queue<ApiContractFile>([_main]);
        while (queue.Count > 0)
        {
            var file = queue.Dequeue();
            foreach (var reference in ExternalReferences(file.Root))
            {
                var part = reference.IndexOf('#', StringComparison.Ordinal) is var hash and >= 0 ? reference[..hash] : reference;
                var (path, refused) = Locate(part, file);
                if (refused is not null)
                {
                    Note($"'{reference}' is not followed: {refused}");
                    continue;
                }
                if (_files.ContainsKey(path!) || _refused.ContainsKey(path!)) continue;
                var why = Read(path!, file.Depth + 1, out var loaded);
                if (why is not null)
                {
                    _refused[path!] = why;
                    Note($"'{reference}' is not followed: {why}");
                    continue;
                }
                _files[path!] = loaded!;
                queue.Enqueue(loaded!);
            }
        }
    }

    private string? Read(string path, int depth, out ApiContractFile? file)
    {
        file = null;
        if (depth > MaxFileDepth) return $"references lead more than {MaxFileDepth} files deep.";
        if (_files.Count - 1 >= MaxReferencedFiles) return $"references lead to more than {MaxReferencedFiles} files.";
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return $"{info.Name} does not exist.";
            if (info.Length > MaxReferencedFileBytes) return $"{info.Name} is larger than {MaxReferencedFileBytes / (1024 * 1024)} MB.";
            file = new ApiContractFile(StructuredText.Parse(File.ReadAllText(path)), path, depth);
            return null;
        }
        catch (FormatException exception)
        {
            return $"{System.IO.Path.GetFileName(path)} could not be read: {exception.Message}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"{System.IO.Path.GetFileName(path)} could not be read: {exception.Message}";
        }
    }

    private void Note(string problem)
    {
        if (_problems.Count < 50 && !_problems.Contains(problem)) _problems.Add(problem);
    }

    /// <summary>Every <c>$ref</c> in a document that names another file, each once.</summary>
    private static IEnumerable<string> ExternalReferences(JsonNode root)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<JsonNode>([root]);
        while (stack.Count > 0)
        {
            switch (stack.Pop())
            {
                case JsonObject obj:
                    foreach (var (name, value) in obj)
                    {
                        if (name == "$ref" && value is JsonValue && value.ToString() is { Length: > 0 } reference && !reference.StartsWith('#') && seen.Add(reference)) yield return reference;
                        else if (value is not null) stack.Push(value);
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array) if (item is not null) stack.Push(item);
                    break;
            }
        }
    }
}
