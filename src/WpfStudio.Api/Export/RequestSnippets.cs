using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>What a request can be copied as.</summary>
public enum SnippetTarget { CurlBash, CurlCmd, PowerShell, CSharp, JavaScript, Python }

/// <summary>
/// "Copy as": one request as a command or a piece of code for somewhere else, with variables filled in. Each target
/// has its own small generator; they all start from the same <see cref="RequestSnapshot"/>, so they send the same thing.
/// </summary>
public static class RequestSnippets
{
    public static IReadOnlyList<(SnippetTarget Target, string Label)> Targets { get; } =
    [
        (SnippetTarget.CurlBash, "curl (bash)"), (SnippetTarget.CurlCmd, "curl (cmd)"), (SnippetTarget.PowerShell, "PowerShell (Invoke-RestMethod)"),
        (SnippetTarget.CSharp, "C# (HttpClient)"), (SnippetTarget.JavaScript, "JavaScript (fetch)"), (SnippetTarget.Python, "Python (requests)"),
    ];

    public static string Label(SnippetTarget target) => Targets.First(entry => entry.Target == target).Label;

    /// <exception cref="ApiRequestException">The request cannot be sent as it stands, for example because its address is empty.</exception>
    /// <param name="includeSecrets">Write out credentials and secret variables; otherwise they become placeholders (see <see cref="RequestSnapshot.Create"/>).</param>
    public static string Generate(SnippetTarget target, ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, bool includeSecrets = false) =>
        Generate(target, RequestSnapshot.Create(request, collection, environment, includeSecrets));

    public static string Generate(SnippetTarget target, RequestSnapshot request) => target switch
    {
        SnippetTarget.CurlBash => CurlExporter.Export(request, CurlShell.Bash),
        SnippetTarget.CurlCmd => CurlExporter.Export(request, CurlShell.Cmd),
        SnippetTarget.PowerShell => PowerShellSnippet.Generate(request),
        SnippetTarget.CSharp => CSharpSnippet.Generate(request),
        SnippetTarget.JavaScript => JavaScriptSnippet.Generate(request),
        _ => PythonSnippet.Generate(request),
    };

    /// <summary>Headers of the same name as one, their values joined with a comma, for targets whose header tables cannot repeat a name.</summary>
    internal static List<KeyValuePair<string, string>> Merged(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var merged = new List<KeyValuePair<string, string>>();
        foreach (var header in headers)
        {
            var index = merged.FindIndex(existing => existing.Key.Equals(header.Key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) merged.Add(header);
            else merged[index] = new(merged[index].Key, merged[index].Value + ", " + header.Value);
        }
        return merged;
    }
}
