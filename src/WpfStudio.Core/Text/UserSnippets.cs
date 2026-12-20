using System.Text.Json;

namespace WpfStudio.Core.Text;

/// <summary>A folder snippets of your own are read from.</summary>
public sealed record UserSnippetFolder(string Path, SnippetSource Source);

/// <summary>Snippets read from the folders, in the order they take precedence, and one line for each file or snippet that was skipped.</summary>
public sealed record UserSnippetLoad(IReadOnlyList<CodeSnippet> Snippets, IReadOnlyList<string> Problems, int Files);

/// <summary>
/// Snippets of your own: Visual Studio <c>.snippet</c> files and <c>.json</c> files in the catalog's own form, from
/// <c>.wpfstudio/snippets</c> in the repository and <c>snippets</c> in the data folder.
/// </summary>
public static class UserSnippets
{
    /// <summary>More than anyone keeps; a folder pointed at something else by mistake stays cheap to read.</summary>
    public const int MaximumFiles = 500;
    public const long MaximumFileSize = 512 * 1024;
    public static readonly string RepositoryFolder = Path.Combine(".wpfstudio", "snippets");

    public static string PersonalFolder(string dataDirectory) => Path.Combine(dataDirectory, "snippets");
    public static string? RepositoryFolderFor(string? workspaceFolder) => string.IsNullOrEmpty(workspaceFolder) ? null : Path.Combine(workspaceFolder, RepositoryFolder);

    /// <summary>
    /// The repository folder first, then the personal one. Within a folder the first file by name wins a shortcut, and a
    /// second snippet with the same shortcut and language is skipped with a problem; across folders the earlier one overrides.
    /// Reads files: call it off the UI thread.
    /// </summary>
    public static UserSnippetLoad Load(IEnumerable<UserSnippetFolder> folders, CancellationToken cancellationToken = default)
    {
        var snippets = new List<CodeSnippet>();
        var problems = new List<string>();
        var claimed = new Dictionary<(string Shortcut, string Extension), (SnippetSource Source, string File)>();
        var files = 0;
        foreach (var folder in folders.OrderByDescending(folder => folder.Source))
        {
            if (!Directory.Exists(folder.Path)) continue;
            string[] paths;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
                paths = Directory.EnumerateFiles(folder.Path, "*", options).Where(IsSnippetFile).Take(MaximumFiles + 1)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Snippets: could not read {folder.Path}: {exception.Message}");
                continue;
            }
            if (paths.Length > MaximumFiles)
            {
                problems.Add($"Snippets: {folder.Path} holds more than {MaximumFiles} snippet files; only the first {MaximumFiles} are read.");
                paths = paths[..MaximumFiles];
            }
            foreach (var path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                files++;
                var relative = Path.GetRelativePath(folder.Path, path);
                SnippetFileResult result;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length > MaximumFileSize)
                    {
                        problems.Add($"Snippets: skipped {path}: larger than {MaximumFileSize / 1024} KB");
                        continue;
                    }
                    result = Read(File.ReadAllText(path), folder.Source, relative);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"Snippets: skipped {path}: {exception.Message}");
                    continue;
                }
                if (result.Snippets.Count == 0 && result.Problems.Count > 0)
                {
                    problems.Add($"Snippets: skipped {path}: {string.Join("; ", result.Problems)}");
                    continue;
                }
                problems.AddRange(result.Problems.Select(problem => $"Snippets: in {path}, skipped {problem}"));
                foreach (var snippet in result.Snippets)
                {
                    if (snippet.IsExpansion && snippet.Shortcut.Length > 0)
                    {
                        var key = (snippet.Shortcut, snippet.Extension);
                        if (claimed.TryGetValue(key, out var owner))
                        {
                            if (owner.Source == folder.Source)
                                problems.Add($"Snippets: in {path}, skipped '{snippet.Shortcut}': {owner.File} already has a {Language(snippet.Extension)} snippet with this shortcut");
                            continue;
                        }
                        claimed[key] = (folder.Source, relative);
                    }
                    snippets.Add(snippet);
                }
            }
        }
        return new(snippets, problems, files);
    }

    public static bool IsSnippetFile(string path) =>
        Path.GetExtension(path).Equals(".snippet", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads one file's text by its extension: <c>.json</c> in the catalog's form, anything else as a Visual Studio snippet.</summary>
    public static SnippetFileResult Read(string text, SnippetSource source, string file) =>
        Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase) ? ReadJson(text, source, file) : VsSnippetReader.Read(text, source, file);

    /// <summary>
    /// The catalog's own form: an array, or an object with a <c>snippets</c> array, of
    /// <c>{ "shortcut", "title", "language": "csharp" | "xaml", "body": "…" or ["line", …], "description", "surroundsWith", "expansion" }</c>.
    /// The body writes fields as <c>$name=default$</c>, as the built-in snippets do.
    /// </summary>
    public static SnippetFileResult ReadJson(string json, SnippetSource source, string file)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 });
        }
        catch (JsonException exception)
        {
            return new([], [$"not valid JSON ({exception.Message})"]);
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("snippets", out var list)) root = list;
            if (root.ValueKind != JsonValueKind.Array) return new([], ["expected an array of snippets, or an object with a \"snippets\" array"]);
            var snippets = new List<CodeSnippet>();
            var problems = new List<string>();
            var index = 0;
            foreach (var item in root.EnumerateArray())
            {
                index++;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"snippet {index}: not an object");
                    continue;
                }
                var shortcut = String(item, "shortcut")?.Trim() ?? "";
                var name = shortcut.Length > 0 ? shortcut : String(item, "title") ?? "untitled";
                var language = String(item, "language") ?? "";
                if (VsSnippetReader.ExtensionFor(language.Trim()) is not { } extension)
                {
                    problems.Add($"snippet {index} ({name}): the language '{language}' is not supported; use csharp or xaml");
                    continue;
                }
                string? body = item.TryGetProperty("body", out var value) ? value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Array when value.EnumerateArray().All(line => line.ValueKind == JsonValueKind.String) => string.Join("\n", value.EnumerateArray().Select(line => line.GetString())),
                    _ => null
                } : null;
                if (string.IsNullOrEmpty(body))
                {
                    problems.Add($"snippet {index} ({name}): it has no body; give a string or an array of lines");
                    continue;
                }
                body = body.ReplaceLineEndings("\n");
                bool expansion = Bool(item, "expansion") ?? true, surround = Bool(item, "surroundsWith") ?? false;
                if (surround && !body.Contains("$selected$", StringComparison.Ordinal))
                {
                    if (!expansion)
                    {
                        problems.Add($"snippet {index} ({name}): surroundsWith needs $selected$ in the body");
                        continue;
                    }
                    surround = false;
                }
                if (!expansion && !surround)
                {
                    problems.Add($"snippet {index} ({name}): it is offered nowhere; set expansion or surroundsWith");
                    continue;
                }
                var title = String(item, "title")?.Trim() is { Length: > 0 } given ? given : name;
                snippets.Add(new CodeSnippet(shortcut, title, extension, body)
                {
                    Source = source, File = file, Description = String(item, "description")?.Trim() ?? "", IsExpansion = expansion, IsSurround = surround
                });
            }
            return new(snippets, problems);
        }
    }

    /// <summary>The user's snippets first, then each built-in one no user expansion overrides by shortcut and language.</summary>
    public static IReadOnlyList<CodeSnippet> Merge(IReadOnlyList<CodeSnippet> builtIn, IReadOnlyList<CodeSnippet> user)
    {
        if (user.Count == 0) return builtIn;
        var overridden = user.Where(snippet => snippet.IsExpansion && snippet.Shortcut.Length > 0).Select(snippet => (snippet.Shortcut, snippet.Extension.ToLowerInvariant())).ToHashSet();
        return [.. user, .. builtIn.Where(snippet => !overridden.Contains((snippet.Shortcut, snippet.Extension.ToLowerInvariant())))];
    }

    private static string Language(string extension) => extension == ".cs" ? "C#" : "XAML";
    private static string? String(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool? Bool(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
