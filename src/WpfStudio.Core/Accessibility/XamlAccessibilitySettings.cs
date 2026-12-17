using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Accessibility;

/// <summary>
/// Whether the XAML accessibility checker runs, and how loudly each of its rules reports. It lives in its own file in the
/// data folder because the language worker, a separate process, reads it for every analysis, and only needs this much.
/// </summary>
public sealed class XamlAccessibilitySettings
{
    public const string FileName = "xaml-accessibility.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public bool Enabled { get; set; } = true;
    /// <summary>Rules set to something other than their default, by id.</summary>
    public Dictionary<string, AccessibilityLevel> Levels { get; set; } = new(StringComparer.Ordinal);

    public AccessibilityLevel LevelOf(string id) => Levels.GetValueOrDefault(id, AccessibilityLevel.Default);

    /// <summary>
    /// The severity a finding is shown with: <paramref name="severity"/> is the rule's own choice for this finding, Info or
    /// Warning. Null when the finding is not shown at all.
    /// </summary>
    public string? Severity(string id, string severity) => !Enabled ? null : LevelOf(id) switch
    {
        AccessibilityLevel.Off => null,
        AccessibilityLevel.Suggestion => "Info",
        AccessibilityLevel.Warning => "Warning",
        _ => severity,
    };

    /// <summary>Two settings with the same stamp report the same findings the same way.</summary>
    public string Stamp
    {
        get
        {
            var stamp = new StringBuilder(Enabled ? "on" : "off");
            foreach (var (id, level) in Levels.Where(pair => pair.Value != AccessibilityLevel.Default).OrderBy(pair => pair.Key, StringComparer.Ordinal))
                stamp.Append(';').Append(id).Append('=').Append(level);
            return stamp.ToString();
        }
    }

    public static string PathIn(string dataDirectory) => Path.Combine(dataDirectory, FileName);

    /// <summary>The settings in <paramref name="path"/>, or the defaults when it is missing, unreadable or not valid.</summary>
    public static XamlAccessibilitySettings Load(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : new(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return new(); }
    }

    public static XamlAccessibilitySettings Parse(string json)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<XamlAccessibilitySettings>(json, Options) ?? new();
            // Keys compare ordinally whatever the serializer built, and unknown rules are forgotten.
            settings.Levels = new(settings.Levels.Where(pair => AccessibilityRules.Find(pair.Key) is not null && Enum.IsDefined(pair.Value)), StringComparer.Ordinal);
            return settings;
        }
        catch (JsonException) { return new(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public Task SaveAsync(string path, CancellationToken token = default) => AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(ToJson()), token);
}
