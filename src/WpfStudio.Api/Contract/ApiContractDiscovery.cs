using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Api.Contract;

/// <summary>
/// Finds OpenAPI descriptions under a folder: JSON and YAML files whose start declares <c>openapi</c>. The search is bounded in
/// depth, in files looked at and in files found, skips build output, packages and tool folders, and reads only the start of each
/// file, so a large solution answers quickly.
/// </summary>
public static partial class ApiContractDiscovery
{
    public const int MaxDepth = 8;
    public const int MaxFilesLooked = 5000;
    public const int MaxFound = 50;
    /// <summary>How much of a file is read to see whether it declares <c>openapi</c>.</summary>
    public const int HeadBytes = 16 * 1024;

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", "packages", "artifacts", "TestResults", ".git", ".vs", ".vscode", ".idea",
    };

    /// <summary>The descriptions under <paramref name="folder"/>, nearest first and then by path; empty when the folder does not exist.</summary>
    public static IReadOnlyList<string> Find(string folder, CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        if (!Directory.Exists(folder)) return found;
        var looked = 0;
        var pending = new Queue<(string Folder, int Depth)>();
        pending.Enqueue((folder, 0));
        while (pending.Count > 0 && found.Count < MaxFound && looked < MaxFilesLooked)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (current, depth) = pending.Dequeue();
            string[] files, folders;
            try
            {
                files = Directory.GetFiles(current);
                folders = depth < MaxDepth ? Directory.GetDirectories(current) : [];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (found.Count >= MaxFound || looked >= MaxFilesLooked) break;
                if (!HasDescriptionExtension(file)) continue;
                looked++;
                if (DeclaresOpenApi(file)) found.Add(file);
            }
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            foreach (var child in folders)
            {
                var name = Path.GetFileName(child);
                if (Skipped.Contains(name) || name.StartsWith('.')) continue;
                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                pending.Enqueue((child, depth + 1));
            }
        }
        return found;
    }

    public static bool HasDescriptionExtension(string path) => Path.GetExtension(path).ToLowerInvariant() is ".json" or ".yaml" or ".yml";

    /// <summary>Whether the start of a file declares an OpenAPI version, as <c>"openapi": "3.1.0"</c> or <c>openapi: 3.0.3</c>.</summary>
    public static bool DeclaresOpenApi(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            var buffer = new byte[HeadBytes];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return DeclaresOpenApiText(Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool DeclaresOpenApiText(string head)
    {
        try
        {
            return JsonDeclaration().IsMatch(head) || YamlDeclaration().IsMatch(head);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    [GeneratedRegex("\"openapi\"\\s*:\\s*\"?3\\.", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex JsonDeclaration();

    [GeneratedRegex("^['\"]?openapi['\"]?\\s*:\\s*['\"]?3\\.", RegexOptions.CultureInvariant | RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex YamlDeclaration();
}
