using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>
/// How a view was rendered for its snapshot, so that a later comparison renders it the same way. The preview has no
/// theme of its own: a view's colours come from its own resources and the application resources named here.
/// </summary>
public sealed record SnapshotSettings(string Scenario, double Width, double Height, bool SizeToRoot = false, PreviewMode Mode = PreviewMode.Source,
    string? ViewType = null, string? ApplicationResources = "App.xaml", bool DesignTimeValues = true, bool InferDesignData = true)
{
    public const string DefaultScenario = "Default";
}

/// <summary>
/// One approved picture: which view (relative to its project folder, forward slashes) and scenario, the picture's
/// path relative to the snapshot folder, how it was rendered, and when and at which commit it was approved.
/// </summary>
public sealed record SnapshotEntry(string View, string File, SnapshotSettings Settings, DateTimeOffset? Approved = null, string? Commit = null);

/// <summary>
/// The <c>snapshots.json</c> beside the pictures. Written the same way every time (entries in a fixed order, keys in a
/// fixed order, forward slashes, LF line ends) so that approving one snapshot changes only that entry's lines in Git.
/// </summary>
public sealed class SnapshotIndex
{
    public const string FileName = "snapshots.json";
    public const int Version = 1;
    private const int MaximumEntries = 20000;
    public static SnapshotIndex Empty { get; } = new([]);

    private SnapshotIndex(List<SnapshotEntry> entries) => Entries = entries;

    public IReadOnlyList<SnapshotEntry> Entries { get; }

    /// <summary>View paths compare without regard to case, as Windows paths do; scenario names are matched exactly.</summary>
    public SnapshotEntry? Find(string view, string scenario) =>
        Entries.FirstOrDefault(entry => string.Equals(entry.View, view, StringComparison.OrdinalIgnoreCase) && entry.Settings.Scenario == scenario);

    /// <summary>A copy with <paramref name="entry"/> added, or in place of the entry for the same view and scenario.</summary>
    public SnapshotIndex With(SnapshotEntry entry)
    {
        var entries = Entries.Where(other => !(string.Equals(other.View, entry.View, StringComparison.OrdinalIgnoreCase) && other.Settings.Scenario == entry.Settings.Scenario)).ToList();
        entries.Add(entry);
        return Sorted(entries);
    }

    public static SnapshotIndex Create(IEnumerable<SnapshotEntry> entries) => Sorted(entries.ToList());

    private static SnapshotIndex Sorted(List<SnapshotEntry> entries)
    {
        entries.Sort(static (first, second) =>
        {
            int order = string.Compare(first.View, second.View, StringComparison.OrdinalIgnoreCase);
            if (order == 0) order = string.CompareOrdinal(first.View, second.View);
            return order != 0 ? order : string.CompareOrdinal(first.Settings.Scenario, second.Settings.Scenario);
        });
        return new(entries);
    }

    public byte[] ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", Version);
            writer.WriteStartArray("snapshots");
            foreach (var entry in Entries)
            {
                var settings = entry.Settings;
                writer.WriteStartObject();
                writer.WriteString("view", entry.View);
                writer.WriteString("scenario", settings.Scenario);
                writer.WriteString("file", entry.File);
                writer.WriteNumber("width", settings.Width);
                writer.WriteNumber("height", settings.Height);
                writer.WriteBoolean("sizeToRoot", settings.SizeToRoot);
                writer.WriteString("mode", settings.Mode.ToString());
                if (settings.ViewType is { Length: > 0 } viewType) writer.WriteString("viewType", viewType);
                if (settings.ApplicationResources is { Length: > 0 } resources) writer.WriteString("applicationResources", resources);
                writer.WriteBoolean("designTimeValues", settings.DesignTimeValues);
                writer.WriteBoolean("inferDesignData", settings.InferDesignData);
                if (entry.Approved is { } approved) writer.WriteString("approved", approved.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                if (entry.Commit is { Length: > 0 } commit) writer.WriteString("commit", commit);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>Reads an index; throws <see cref="InvalidDataException"/> with a message that says what to fix.</summary>
    public static SnapshotIndex Parse(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith("\uFEFF"u8)) json = json[3..];
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 8 });
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int number) || number != Version)
                throw Invalid("Its version must be 1.");
            if (!root.TryGetProperty("snapshots", out var list) || list.ValueKind != JsonValueKind.Array) throw Invalid("It needs a \"snapshots\" list.");
            if (list.GetArrayLength() > MaximumEntries) throw Invalid($"It lists more than {MaximumEntries} snapshots.");
            var entries = new List<SnapshotEntry>();
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw Invalid("Each snapshot must be an object.");
                string view = Required(item, "view"), scenario = Required(item, "scenario"), file = Required(item, "file");
                if (!IsSafeRelative(file)) throw Invalid($"The file \"{file}\" must be a relative path inside the snapshot folder.");
                double width = Number(item, "width"), height = Number(item, "height");
                if (!Enum.TryParse(Text(item, "mode") ?? nameof(PreviewMode.Source), ignoreCase: true, out PreviewMode mode) || !Enum.IsDefined(mode))
                    throw Invalid($"The mode of \"{view}\" must be Source or Compiled.");
                DateTimeOffset? approved = null;
                if (Text(item, "approved") is { } when)
                {
                    if (!DateTimeOffset.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)) throw Invalid($"The approval time of \"{view}\" is not a date.");
                    approved = parsed.ToUniversalTime();
                }
                entries.Add(new(view.Replace('\\', '/'), file.Replace('\\', '/'),
                    new(scenario, width, height, Flag(item, "sizeToRoot", false), mode, Text(item, "viewType"),
                        item.TryGetProperty("applicationResources", out _) ? Text(item, "applicationResources") : null,
                        Flag(item, "designTimeValues", true), Flag(item, "inferDesignData", true)),
                    approved, Text(item, "commit")));
            }
            return Sorted(entries);
        }
        catch (JsonException exception)
        {
            throw Invalid("It is not valid JSON: " + exception.Message);
        }
    }

    /// <summary>Whether <paramref name="file"/> stays inside the folder it is relative to, on any system.</summary>
    internal static bool IsSafeRelative(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Contains(':') || file.StartsWith('/') || file.StartsWith('\\')) return false;
        return file.Replace('\\', '/').Split('/').All(part => part.Length > 0 && part is not ("." or ".."));
    }

    private static string Required(JsonElement item, string name) =>
        Text(item, name) is { Length: > 0 } value ? value : throw Invalid($"Each snapshot needs \"{name}\".");

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement item, string name, bool fallback) =>
        item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;

    private static double Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) && number > 0
            ? number : throw Invalid($"Each snapshot needs a positive \"{name}\".");

    private static InvalidDataException Invalid(string reason) => new($"The snapshot index {FileName} cannot be read. {reason} Fix the file or delete it and approve the snapshots again.");
}
