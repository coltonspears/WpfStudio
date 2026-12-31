using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

public static partial class ProjectDiscovery
{
    private static readonly string[] FileItemTypes = ["Compile", "Page", "ApplicationDefinition", "Resource", "EmbeddedResource", "SplashScreen", "Content", "None"];
    /// <summary>Whether items of this type are the project's files, as opposed to its references and settings.</summary>
    internal static bool IsFileItem(string itemType) => FileItemTypes.Contains(itemType);

    /// <summary>
    /// The C# projects a workspace file names: the project itself, the ones its solution lists, or the ones a solution filter
    /// picks out of its solution. <see cref="ReadLayout"/> also gives the projects a filter leaves out.
    /// </summary>
    public static IReadOnlyList<string> GetProjectPaths(string workspacePath)
    {
        var layout = ReadLayout(workspacePath);
        return layout.Chosen ?? layout.Projects.Select(project => project.Path).ToArray();
    }

    /// <summary>
    /// Evaluates with the .NET SDK, or with <paramref name="msbuildPath"/> and the <paramref name="solutionPath"/> folder as SolutionDir
    /// to see a legacy project the way Visual Studio's MSBuild built it.
    /// </summary>
    internal static async Task<EvaluatedProject> EvaluateAsync(string projectPath, string configuration, string? framework, CancellationToken cancellationToken,
        string? solutionPath = null, string? msbuildPath = null)
    {
        var arguments = new List<string> { projectPath, "-nologo", $"-p:Configuration={configuration}", "-getProperty:TargetFramework,TargetFrameworks,OutputType,TargetPath,AssemblyName,Configurations,ProjectAssetsFile,TargetFrameworkMoniker", "-getItem:" + string.Join(',', FileItemTypes.Concat(DependencyItemTypes)) };
        if (!string.IsNullOrWhiteSpace(framework)) arguments.Add($"-p:TargetFramework={framework}");
        if (SolutionDirArgument(projectPath, solutionPath) is { } solutionDir) arguments.Add(solutionDir);
        var directory = System.IO.Path.GetDirectoryName(projectPath)!;
        var result = msbuildPath is null ? (ExitCode: -1, Output: "", Error: "")
            : await ProcessRunner.CaptureAsync(ProcessRunner.Create(msbuildPath, directory, arguments), cancellationToken);
        // MSBuild before Visual Studio 2022 17.8 has no -getProperty switch; the .NET SDK evaluates most legacy projects too.
        if (result.ExitCode != 0) result = await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(directory, ["msbuild", .. arguments]), cancellationToken);
        if (result.ExitCode != 0) throw new InvalidOperationException($"Project evaluation failed for {projectPath}: {result.Error} {result.Output}");
        using var json = ParseEvaluation(result.Output);
        var properties = json.RootElement.GetProperty("Properties");
        string Property(string name) => properties.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        var files = new Dictionary<string, WorkspaceFile>(StringComparer.OrdinalIgnoreCase);
        var resources = new List<EvaluatedXamlResource>();
        var items = json.RootElement.GetProperty("Items");
        foreach (var group in items.EnumerateObject().Where(group => FileItemTypes.Contains(group.Name)))
        foreach (var item in group.Value.EnumerateArray())
        {
            var path = item.TryGetProperty("FullPath", out var fullPath) ? fullPath.GetString() : null;
            if (string.IsNullOrEmpty(path)) continue;
            var link = item.TryGetProperty("Link", out var logicalPath) ? logicalPath.GetString() : null;
            files.TryAdd(path, new WorkspaceFile(path, System.IO.Path.GetFileName(path), group.Name, LogicalPath: string.IsNullOrWhiteSpace(link) ? null : link));
            if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && group.Name is "Page" or "ApplicationDefinition" or "Resource" or "Content")
            {
                string? Metadata(string name) => item.TryGetProperty(name, out var value) ? value.GetString() : null;
                string? identity = group.Name == "Content" ? Metadata("TargetPath") : Metadata("LogicalName");
                if (group.Name == "Content" && Metadata("CopyToOutputDirectory") is not ("Always" or "PreserveNewest" or "IfDifferent"))
                    identity = null;
                // WPF carries LogicalName/Link from markup items into generated BAML.
                // Content needs an evaluated deployment path; its source location is
                // not proof of where a custom build will place it.
                if (group.Name != "Content" && string.IsNullOrWhiteSpace(identity))
                {
                    var perceived = string.IsNullOrWhiteSpace(link) ? path : System.IO.Path.GetFullPath(link, System.IO.Path.GetDirectoryName(projectPath)!);
                    identity = System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(projectPath)!, perceived);
                    if (identity.StartsWith(".." + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        identity = System.IO.Path.GetFileName(perceived); // WPF ResourcesGenerator's outside-project fallback.
                }
                identity = NormalizeResourcePath(identity);
                resources.Add(new(System.IO.Path.GetFullPath(path), identity, group.Name,
                    identity is null ? "The evaluated resource output path is unavailable or unsupported." : null));
            }
        }
        // The outer evaluation of a multi-target project falls back to Microsoft.Common's default framework identity; it has none of its own.
        var moniker = string.IsNullOrWhiteSpace(Property("TargetFramework")) && !string.IsNullOrWhiteSpace(Property("TargetFrameworks")) ? "" : Property("TargetFrameworkMoniker");
        return new EvaluatedProject(Property("TargetFramework"), Property("TargetFrameworks"), Property("TargetPath"), Property("OutputType"), files.Values.ToArray(), Property("AssemblyName"), Property("Configurations"), resources.ToArray(),
            string.IsNullOrWhiteSpace(Property("ProjectAssetsFile")) ? null : System.IO.Path.GetFullPath(Property("ProjectAssetsFile"), System.IO.Path.GetDirectoryName(projectPath)!),
            moniker.Length == 0 ? null : moniker, ReadEvaluatedDependencies(projectPath, items, Property("TargetFramework"), Property("TargetFrameworks"), moniker));
    }

    private static JsonDocument ParseEvaluation(string output)
    {
        try { return ParseJsonOutput(output); }
        catch (JsonException exception) { throw new InvalidOperationException("MSBuild did not return project evaluation data.", exception); }
    }

    /// <summary>Reads a command's JSON from its standard output. The SDK can print a notice first, so the document starts at the
    /// first line that opens with a brace; a brace inside a notice does not count. Throws <see cref="JsonException"/> if no line does.</summary>
    public static JsonDocument ParseJsonOutput(string standardOutput)
    {
        var start = JsonOutputStart(standardOutput);
        return JsonDocument.Parse(start >= 0 ? standardOutput[start..] : "");
    }

    /// <summary>Where a command's JSON starts in its standard output by the rule of <see cref="ParseJsonOutput"/>, or -1.</summary>
    public static int JsonOutputStart(string standardOutput) => JsonLineRegex().Match(standardOutput) is { Success: true } start ? start.Index : -1;

    [GeneratedRegex(@"^\s*\{", RegexOptions.Multiline)]
    private static partial Regex JsonLineRegex();

    /// <summary>A solution build defines SolutionDir itself; a project built from a solution receives it the way Visual Studio passes it.</summary>
    internal static string? SolutionDirArgument(string targetPath, string? solutionPath) =>
        string.IsNullOrWhiteSpace(solutionPath) || !targetPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? null
            : "-p:SolutionDir=" + System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(solutionPath))!) + System.IO.Path.DirectorySeparatorChar;

    private static string? NormalizeResourcePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 2048) return null;
        path = path.Replace('\\', '/');
        if (path.StartsWith('/') || path.Contains(':') || path.Contains('?') || path.Contains('#') || path.Any(char.IsControl)) return null;
        var parts = path.Split('/');
        if (parts.Any(part => part.Length == 0 || part is "." or "..")) return null;
        return path;
    }

    internal static IReadOnlyList<WorkspaceFile> FallbackFiles(string projectPath)
    {
        var files = new List<WorkspaceFile>();
        var queue = new Queue<string>();
        queue.Enqueue(System.IO.Path.GetDirectoryName(projectPath)!);
        while (queue.TryDequeue(out var directory))
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(directory)) files.Add(new WorkspaceFile(path, System.IO.Path.GetFileName(path), "File"));
                foreach (var child in Directory.EnumerateDirectories(directory))
                    if (System.IO.Path.GetFileName(child) is not ("bin" or "obj" or ".git" or ".vs" or "node_modules") && (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) queue.Enqueue(child);
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return files;
    }

    // A project line of a .sln: its type, then its name, path and id. The path of a solution folder is its name.
    [GeneratedRegex("^Project\\(\"\\{(?<type>[^}]*)\\}\"\\)\\s*=\\s*\"(?<name>[^\"]*)\",\\s*\"(?<path>[^\"]+)\"(,\\s*\"\\{(?<id>[^}]*)\\}\")?", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex SolutionProjectRegex();

    // The section of a .sln that says which solution folder each project and folder is in.
    [GeneratedRegex(@"GlobalSection\(NestedProjects\)(?<entries>.*?)EndGlobalSection", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex NestedProjectsRegex();

    // One line of that section: the id of a project or folder, then the id of the folder it is in.
    [GeneratedRegex(@"\{(?<id>[^}]*)\}\s*=\s*\{(?<folder>[^}]*)\}")]
    private static partial Regex NestedProjectRegex();

    public static IReadOnlyList<string> GetDeclaredConfigurations(string workspacePath)
    {
        try
        {
            // A solution filter has the configurations of the solution it points at.
            if (IsSolutionFilter(workspacePath)) workspacePath = ReadSolutionFilter(System.IO.Path.GetFullPath(workspacePath)).SolutionPath;
            if (workspacePath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
            {
                var match = Regex.Match(SharedFile.ReadAllText(workspacePath), @"GlobalSection\(SolutionConfigurationPlatforms\)[^\r\n]*\r?\n(?<entries>.*?)EndGlobalSection", RegexOptions.Singleline);
                return match.Groups["entries"].Value.Split('\n').Where(line => line.Contains('='))
                    .Select(line => line.Split('=')[0].Trim().Split('|')[0]).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            var xml = XDocument.Load(workspacePath);
            if (workspacePath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
                return xml.Descendants().Where(element => element.Name.LocalName == "BuildType").Select(element => (string?)element.Attribute("Name")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return xml.Descendants().Where(element => element.Name.LocalName == "Configurations").SelectMany(element => element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(name => !name.Contains("$(", StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception exception) when (exception is IOException or System.Xml.XmlException or InvalidDataException) { return []; }
    }

    internal sealed record EvaluatedXamlResource(string Path, string? ResourcePath, string Kind, string? Status);
    internal sealed record EvaluatedProject(string TargetFramework, string TargetFrameworks, string OutputPath, string OutputType, IReadOnlyList<WorkspaceFile> Files, string AssemblyName, string Configurations, IReadOnlyList<EvaluatedXamlResource> XamlResources, string? ProjectAssetsPath = null,
        string? TargetFrameworkMoniker = null, IReadOnlyList<ProjectDependency>? Dependencies = null);
}
