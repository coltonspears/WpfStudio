using System.Text;
using System.Text.Json;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>A key of one of the project's appsettings files, with its value and the file it comes from.</summary>
public sealed record UserSecretsConfigKey(string Key, string Value, string FilePath)
{
    public string FileName => Path.GetFileName(FilePath);
}

/// <summary>What the project's appsettings files declare: their keys, and the files that could not be read (named, with the reason).</summary>
public sealed record UserSecretsConfiguration(IReadOnlyList<UserSecretsConfigKey> Keys, IReadOnlyList<string> Problems)
{
    public static readonly UserSecretsConfiguration Empty = new([], []);
}

/// <summary>
/// Reads the configuration keys a project declares in <c>appsettings.json</c> and <c>appsettings.*.json</c> next to its project
/// file, and plans the one edit this feature makes to such a file: replacing a value with an empty string, in place, so the
/// rest of the file (comments, order, indentation, line breaks) stays exactly as written.
/// </summary>
public static class UserSecretsAppSettings
{
    /// <summary>Files larger than this are not read: configuration files are small, and a huge one is not worth holding up the overlay.</summary>
    public const long MaxFileBytes = 4 * 1024 * 1024;

    /// <summary>appsettings.json first, then the environment files by name.</summary>
    public static IReadOnlyList<string> FindFiles(string projectDirectory)
    {
        if (!Directory.Exists(projectDirectory)) return [];
        return [.. Directory.EnumerateFiles(projectDirectory, "appsettings*.json", SearchOption.TopDirectoryOnly)
            .Where(path => Path.GetFileName(path) is var name && (name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) || name.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(path => Path.GetFileName(path).Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Reads every appsettings file of the project folder. Blocking; call it off the UI thread.</summary>
    public static UserSecretsConfiguration Read(string projectDirectory, CancellationToken cancellationToken)
    {
        var keys = new List<UserSecretsConfigKey>();
        var problems = new List<string>();
        foreach (var path in FindFiles(projectDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    problems.Add($"{Path.GetFileName(path)} is too large to read here.");
                    continue;
                }
                var (text, _) = TextEncoding.Decode(File.ReadAllBytes(path));
                var parsed = UserSecretsJson.Parse(text, Path.GetFileName(path));
                if (parsed.Problem is { } problem)
                {
                    problems.Add(problem);
                    continue;
                }
                keys.AddRange(parsed.Pairs.Select(pair => new UserSecretsConfigKey(pair.Key, pair.Value, path)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(path)} could not be read: {exception.Message}");
            }
        }
        return new(keys, problems);
    }

    /// <summary>
    /// The text with the value of <paramref name="key"/> replaced by an empty string; null when the file does not declare the
    /// key as a single value (or is not valid JSON). Every declaration of the key is emptied, since the configuration system
    /// takes the last one; nothing else in the text changes.
    /// </summary>
    public static string? EmptyValue(string text, string key)
    {
        var bom = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        var bytes = Encoding.UTF8.GetBytes(text[bom..]);
        var spans = new List<(int Start, int Length)>();
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var segments = new List<string>();
            // One entry per open object or array: whether it is an array, and the index its next item gets.
            var containers = new List<(bool IsArray, int Next)>();
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        segments.Add(reader.GetString()!);
                        break;
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        EnterValue();
                        containers.Add((reader.TokenType == JsonTokenType.StartArray, 0));
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        containers.RemoveAt(containers.Count - 1);
                        LeaveValue();
                        break;
                    default:
                        EnterValue();
                        if (segments.Count > 0 && string.Equals(string.Join(':', segments), key, StringComparison.OrdinalIgnoreCase))
                            spans.Add(((int)reader.TokenStartIndex, reader.ValueSpan.Length + (reader.TokenType == JsonTokenType.String ? 2 : 0)));
                        LeaveValue();
                        break;
                }
            }
            void EnterValue()
            {
                if (containers.Count > 0 && containers[^1].IsArray)
                {
                    segments.Add(containers[^1].Next.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    containers[^1] = (true, containers[^1].Next + 1);
                }
            }
            void LeaveValue()
            {
                if (containers.Count > 0 && segments.Count > 0) segments.RemoveAt(segments.Count - 1);
            }
        }
        catch (JsonException)
        {
            return null;
        }
        if (spans.Count == 0) return null;
        var result = new StringBuilder(text);
        foreach (var (start, length) in spans.OrderByDescending(span => span.Start))
        {
            var charStart = bom + Encoding.UTF8.GetCharCount(bytes, 0, start);
            var charLength = Encoding.UTF8.GetCharCount(bytes, start, length);
            result.Remove(charStart, charLength).Insert(charStart, "\"\"");
        }
        return result.ToString();
    }

    /// <summary>
    /// Null when <paramref name="after"/> reads as <paramref name="before"/> with only <paramref name="key"/> emptied; otherwise
    /// what is wrong, naming no value.
    /// </summary>
    public static string? VerifyEmptied(string before, string after, string key, string fileName)
    {
        var old = UserSecretsJson.Parse(before, fileName);
        var now = UserSecretsJson.Parse(after, fileName);
        if (now.Problem is { } problem) return problem;
        if (old.Pairs.Count != now.Pairs.Count) return $"the change would add or remove keys of {fileName}";
        for (var i = 0; i < old.Pairs.Count; i++)
        {
            var (was, @is) = (old.Pairs[i], now.Pairs[i]);
            if (!string.Equals(was.Key, @is.Key, StringComparison.Ordinal)) return $"the change would alter keys of {fileName}";
            var target = string.Equals(was.Key, key, StringComparison.OrdinalIgnoreCase);
            if (target ? @is.Value.Length != 0 : !string.Equals(was.Value, @is.Value, StringComparison.Ordinal))
                return target ? $"{key} is not empty after the change" : $"the change would alter {@is.Key} as well";
        }
        return null;
    }
}
