using System.Text.Json;

namespace WpfStudio.Extensions.Settings;

/// <summary>
/// Reads the file in which an extension describes its settings, usually <c>registration.json</c>.
/// </summary>
public static class SettingsManifestReader
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// Reads what a file describes.
    /// </summary>
    /// <param name="content">The file's content.</param>
    /// <exception cref="JsonException">The file can't be read.</exception>
    public static IReadOnlyList<DeclaredCategory> Read(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var manifest = JsonDocument.Parse(stream, Options);
        var titles = MembersOf(manifest.RootElement, "categories")
            .ToDictionary(category => category.Name, category => TextOf(category.Value, "title") ?? LastPartOf(category.Name), StringComparer.Ordinal);

        return
        [
            .. MembersOf(manifest.RootElement, "properties")
                .Select(ReadSetting)
                .GroupBy(setting => CategoryOf(setting.Id, titles.Keys))
                .Select(group => new DeclaredCategory(
                    group.Key,
                    titles.GetValueOrDefault(group.Key) ?? LastPartOf(group.Key),
                    [.. group.OrderBy(setting => setting.Order)]))
        ];
    }

    private static DeclaredSetting ReadSetting(JsonProperty property)
    {
        var description = property.Value;
        var kind = KindOf(TextOf(description, "type"));

        return new DeclaredSetting(property.Name, kind)
        {
            Title = TextOf(description, "title") ?? LastPartOf(property.Name),
            Detail = TextOf(description, "description") ?? "",
            Default = Find(description, "default")?.GetRawText() ?? EmptyOf(kind),
            Choices = ReadChoices(description),
            Minimum = NumberOf(description, "minimum"),
            Maximum = NumberOf(description, "maximum"),
            Order = (int)(NumberOf(description, "order") ?? 0)
        };
    }

    private static IReadOnlyList<SettingChoice> ReadChoices(JsonElement description)
    {
        var values = ItemsOf(description, "enum");
        var titles = ItemsOf(description, "enumItemLabels").Select(PlainTextOf).ToList();

        // Without a name of its own for each, the user couldn't tell them apart.
        var isNamed = titles.Count == values.Count && titles.All(title => title is not null) && titles.Distinct().Count() == titles.Count;

        return [.. values.Select((value, index) => new SettingChoice(value.GetRawText(), (isNamed ? titles[index] : null) ?? value.ToString()))];
    }

    private static SettingKind KindOf(string? type) => type switch
    {
        "boolean" => SettingKind.Switch,
        "string"  => SettingKind.Text,
        "integer" => SettingKind.Whole,
        "number"  => SettingKind.Number,
        _         => SettingKind.Other
    };

    private static string EmptyOf(SettingKind kind) => kind switch
    {
        SettingKind.Switch                      => "false",
        SettingKind.Text                        => "\"\"",
        SettingKind.Whole or SettingKind.Number => "0",
        _                                       => "null"
    };

    // A setting belongs to the closest of the categories whose name its own begins with.
    private static string CategoryOf(string setting, IEnumerable<string> categories) =>
        categories.Where(category => setting.StartsWith(category + ".", StringComparison.Ordinal)).MaxBy(category => category.Length)
        ?? setting[..Math.Max(0, setting.LastIndexOf('.'))];

    private static string LastPartOf(string name) => name.Split('.').Last();

    private static IEnumerable<JsonProperty> MembersOf(JsonElement parent, string name) =>
        Find(parent, name) is { ValueKind: JsonValueKind.Object } found ? found.EnumerateObject() : [];

    private static IReadOnlyList<JsonElement> ItemsOf(JsonElement parent, string name) =>
        Find(parent, name) is { ValueKind: JsonValueKind.Array } found ? [.. found.EnumerateArray()] : [];

    private static string? TextOf(JsonElement parent, string name) => Find(parent, name) is { } found ? PlainTextOf(found) : null;

    // A text that begins with @ stands in the resources of the package, which aren't read without running it.
    private static string? PlainTextOf(JsonElement text) =>
        text.ValueKind == JsonValueKind.String && text.GetString() is { Length: > 0 } plain && !plain.StartsWith('@') ? plain : null;

    private static double? NumberOf(JsonElement parent, string name) => Find(parent, name) is { ValueKind: JsonValueKind.Number } found ? found.GetDouble() : null;

    private static JsonElement? Find(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var found) ? found : null;
}
