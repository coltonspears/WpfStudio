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
    public static XamlAccessibilitySettings Load(string path) => Load(path, out _);

    /// <summary>
    /// The settings in <paramref name="path"/>, or the defaults. <paramref name="problem"/> says why a file that is there could not be
    /// used; it is null when the file is missing or was read.
    /// </summary>
    public static XamlAccessibilitySettings Load(string path, out string? problem)
    {
        problem = null;
        try
        {
            if (!File.Exists(path)) return new();
            return TryParse(File.ReadAllText(path), out var settings, out problem) ? settings : new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = exception.Message;
            return new();
        }
    }

    public static XamlAccessibilitySettings Parse(string json) => TryParse(json, out var settings, out _) ? settings : new();

    /// <summary>Whether <paramref name="json"/> holds settings; <paramref name="problem"/> says what is wrong when it does not.</summary>
    public static bool TryParse(string json, out XamlAccessibilitySettings settings, out string? problem)
    {
        problem = null;
        try
        {
            if (JsonSerializer.Deserialize<XamlAccessibilitySettings>(json, Options) is not { } read)
            {
                settings = new();
                problem = "it holds no settings";
                return false;
            }
            // Keys compare ordinally whatever the serializer built, and unknown rules are forgotten.
            read.Levels = new((read.Levels ?? []).Where(pair => AccessibilityRules.Find(pair.Key) is not null && Enum.IsDefined(pair.Value)), StringComparer.Ordinal);
            settings = read;
            return true;
        }
        catch (JsonException exception)
        {
            settings = new();
            problem = exception.Message;
            return false;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>
    /// Writes the settings to <paramref name="path"/>. A file there that could not be read as settings is kept first, beside it, as
    /// the path this returns; it is null when nothing needed keeping. If the copy cannot be made, nothing is written.
    /// </summary>
    public async Task<string?> SaveAsync(string path, CancellationToken token = default)
    {
        var kept = KeepIfDamaged(path);
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(ToJson()), token).ConfigureAwait(false);
        return kept;
    }

    private static string? KeepIfDamaged(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            if (TryParse(File.ReadAllText(path), out _, out _)) return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        var directory = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var copy = Path.Combine(directory, stem + ".unreadable.json");
        for (int i = 2; File.Exists(copy); i++) copy = Path.Combine(directory, $"{stem}.unreadable-{i}.json");
        File.Copy(path, copy, overwrite: false);
        return copy;
    }
}
