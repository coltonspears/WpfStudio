using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Wpf;

/// <summary>A project's own sample values. <paramref name="Path"/> is where they are, or would be, kept.</summary>
public sealed record PreviewSampleCatalogResult(string? Path, IReadOnlyList<PreviewSampleValue> Values, string? Warning = null);

/// <summary>
/// Reads and writes the sample values a project keeps for its previews: <c>wpfstudio.samples.json</c> beside the project
/// file, which names members and the values they show.
/// </summary>
/// <example>{ "version": 1, "values": { "Order.Customer": ["Ada Lovelace", "Grace Hopper"], "Total": [19.5, 240] } }</example>
public static class PreviewSampleCatalog
{
    public const string FileName = "wpfstudio.samples.json";
    public const int MaximumMembers = 500;
    public const int MaximumValues = 100;
    private const int MaximumLength = 262144;
    private const int MaximumText = 4000;
    private static readonly JsonDocumentOptions Reading = new() { MaxDepth = 8, AllowDuplicateProperties = false, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions Writing = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<PreviewSampleCatalogResult> LoadAsync(string? projectDirectory, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory)) return new(null, []);
        string path = Path.Combine(Path.GetFullPath(projectDirectory), FileName);
        try
        {
            if (!File.Exists(path)) return new(path, []);
            return new(path, Values(await ReadAsync(path, token).ConfigureAwait(false)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        {
            return new(path, [], $"{FileName} was not used: {exception.Message}");
        }
    }

    /// <summary><paramref name="request"/> with the values its project keeps, so that every preview of a view shows the same data.</summary>
    public static async Task<PreviewRequest> ApplyAsync(PreviewRequest request, CancellationToken token = default)
    {
        if (request.Sample?.Values is not null || !request.UseDesignTimeValues || request.Mode != PreviewMode.Source) return request;
        var catalog = await LoadAsync(request.ProjectDirectory, token).ConfigureAwait(false);
        return catalog.Values.Count == 0 ? request : request with { Sample = (request.Sample ?? new()) with { Values = catalog.Values } };
    }

    /// <summary>
    /// Replaces the values of the members named, and keeps the rest of the file. A member given no values goes back to
    /// generated ones. Returns the file written.
    /// </summary>
    public static async Task<string> SaveAsync(string projectDirectory, IReadOnlyList<PreviewSampleValue> values, CancellationToken token = default)
    {
        string path = Path.Combine(Path.GetFullPath(projectDirectory), FileName);
        var root = File.Exists(path) ? await ReadAsync(path, token).ConfigureAwait(false) : new JsonObject { ["version"] = 1 };
        // Checked before anything is written, so a file this version cannot read is never replaced by what it could make of it.
        _ = Values(root);
        if (root["values"] is not JsonObject members) root["values"] = members = [];
        foreach (var value in values)
        {
            string name = Checked(value.Member);
            // The spelling the file already uses stays, since members are matched whatever their case.
            string key = members.Select(member => member.Key).FirstOrDefault(member => member.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
            if (value.Values.Count == 0) members.Remove(key);
            else members[key] = new JsonArray([.. value.Values.Take(MaximumValues).Select(text => (JsonNode?)JsonValue.Create(Clip(text)))]);
        }
        if (members.Count > MaximumMembers) throw new InvalidDataException($"The file holds values for at most {MaximumMembers} members.");
        string json = root.ToJsonString(Writing) + Environment.NewLine;
        if (json.Length > MaximumLength) throw new InvalidDataException("The sample values are too large to keep in one file.");
        string temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, json, new UTF8Encoding(false), token).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
        return path;
    }

    private static async Task<JsonObject> ReadAsync(string path, CancellationToken token)
    {
        if (new FileInfo(path).Length > MaximumLength) throw new InvalidDataException("The file is larger than 256 KB.");
        string text = await SharedFile.ReadAllTextAsync(path, token).ConfigureAwait(false);
        return JsonNode.Parse(text, documentOptions: Reading) as JsonObject ?? throw new InvalidDataException("The file is not a JSON object.");
    }

    private static List<PreviewSampleValue> Values(JsonObject root)
    {
        if (root["version"] is not JsonValue version || !version.TryGetValue(out int number) || number != 1) throw new InvalidDataException("Its version is not 1.");
        var result = new List<PreviewSampleValue>();
        if (root["values"] is not { } node) return result;
        if (node is not JsonObject members) throw new InvalidDataException("Its values are not an object of members.");
        if (members.Count > MaximumMembers) throw new InvalidDataException($"It names more than {MaximumMembers} members.");
        foreach (var (name, value) in members)
        {
            // One value stands for a list of one.
            string[] texts = value is JsonArray list ? [.. list.Take(MaximumValues).Select(item => Text(item, name))] : [Text(value, name)];
            result.Add(new(Checked(name), texts));
        }
        return result;
    }

    private static string Text(JsonNode? node, string member) => node switch
    {
        null => "",
        JsonValue value when value.TryGetValue(out string? text) => Clip(text),
        JsonValue value => value.ToJsonString(),
        _ => throw new InvalidDataException($"The values of {member} are not text, numbers, true or false.")
    };

    private static string Checked(string member)
    {
        string name = member.Trim();
        string[] parts = name.Split('.');
        if (parts.Length > 2 || parts.Any(part => part.Length is 0 or > 200 || part.Any(character => !char.IsLetterOrDigit(character) && character != '_')))
            throw new InvalidDataException($"'{Clip(member)}' does not name a member. Write Property, or Type.Property.");
        return name;
    }

    private static string Clip(string text) => text.Length <= MaximumText ? text : text[..MaximumText];
}
