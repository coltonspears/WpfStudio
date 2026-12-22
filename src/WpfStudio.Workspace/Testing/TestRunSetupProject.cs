using System.Text.Json;

namespace WpfStudio.Workspace.Testing;

/// <summary>
/// How a test project is run. <see cref="VSTest"/> projects run with <c>dotnet test</c>. <see cref="TestingPlatform"/> projects are
/// Microsoft.Testing.Platform applications, which the .NET 10 SDK no longer runs that way: the built application is run itself, with the
/// arguments that platform takes. <see cref="Unsupported"/> projects cannot be run from here, and the project's reason says why.
/// </summary>
public enum TestRunSetupRunner { VSTest, TestingPlatform, Unsupported }

/// <summary>
/// What a run needs to know about a test project beyond its path: how it runs, the frameworks it targets, and the settings file its own
/// <c>RunSettingsFilePath</c> names. <paramref name="Reason"/> says why an <see cref="TestRunSetupRunner.Unsupported"/> project cannot run.
/// <paramref name="IsEvaluated"/> is false when only the project's files were read and MSBuild was not asked, which is enough to tell that
/// a project uses nothing but VSTest.
/// </summary>
public sealed record TestRunSetupProject(string Path, TestRunSetupRunner Runner, IReadOnlyList<string> Frameworks, string? RunSettingsFile = null, string? Reason = null,
    bool IsEvaluated = true)
{
    /// <summary>What the Tests pane writes beside the project, or empty for a project that runs as it always did.</summary>
    public string Note => Runner switch
    {
        TestRunSetupRunner.TestingPlatform => "Microsoft.Testing.Platform",
        TestRunSetupRunner.Unsupported => Reason ?? UnsupportedReason,
        _ => ""
    };

    public const string UnsupportedReason = "This project uses Microsoft.Testing.Platform: run it from the terminal";
    public const string NativeXunitReason = "This project uses xUnit.net v3 without Microsoft.Testing.Platform: set UseMicrosoftTestingPlatformRunner to true in it, or run it from the terminal";

    /// <summary>The properties a project is evaluated for: those that say which test platform it uses, and those a run reads.</summary>
    internal static readonly string[] Properties = ["TargetFramework", "TargetFrameworks", "TargetPath", "OutputType", "RunSettingsFilePath", "IsTestingPlatformApplication",
        "UseMicrosoftTestingPlatformRunner", "EnableMSTestRunner", "EnableNUnitRunner", "TestingPlatformDotnetTestSupport"];

    // Words in a project, its imported props or global.json that can turn Microsoft.Testing.Platform on. Without any of them the project
    // runs with VSTest, and MSBuild need not be asked.
    private static readonly string[] Hints = ["TestingPlatform", "MSTestRunner", "NUnitRunner", "xunit.v3", "MSTest.Sdk", "\"MSTest\"", "TUnit"];

    /// <summary>True when <paramref name="text"/>, a project file or one it imports, names something that can make it a Microsoft.Testing.Platform project.</summary>
    public static bool HasPlatformHints(string text) => Hints.Any(hint => text.Contains(hint, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when <paramref name="json"/>, the text of a global.json, asks <c>dotnet test</c> of the .NET 10 SDK to run Microsoft.Testing.Platform:
    /// <c>"test": { "runner": "Microsoft.Testing.Platform" }</c>. Text that is not JSON asks for nothing.
    /// </summary>
    public static bool AsksForTestingPlatform(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("test", out var test) && test.ValueKind == JsonValueKind.Object
                && test.TryGetProperty("runner", out var runner) && runner.ValueKind == JsonValueKind.String
                && string.Equals(runner.GetString(), "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// How a project with these evaluated properties and package references runs. <paramref name="globalJsonAsks"/> is whether the
    /// global.json over the project asks for Microsoft.Testing.Platform.
    /// </summary>
    public static (TestRunSetupRunner Runner, string? Reason) Detect(IReadOnlyDictionary<string, string> properties, IEnumerable<string> packages, bool globalJsonAsks)
    {
        bool Is(string name) => properties.TryGetValue(name, out var value) && string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        bool IsOff(string name) => properties.TryGetValue(name, out var value) && string.Equals(value.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        var names = packages.ToArray();
        bool xunitThree = names.Any(name => name.StartsWith("xunit.v3", StringComparison.OrdinalIgnoreCase));
        bool application = Is("IsTestingPlatformApplication");
        bool chosen = Is("UseMicrosoftTestingPlatformRunner") || Is("EnableMSTestRunner") || Is("EnableNUnitRunner") || Is("TestingPlatformDotnetTestSupport");
        // xUnit.net v3 builds a test application either way, which only runs on Microsoft.Testing.Platform when asked to.
        if (xunitThree && (application || globalJsonAsks) && !Is("UseMicrosoftTestingPlatformRunner")) return (TestRunSetupRunner.Unsupported, NativeXunitReason);
        if (application || chosen) return (TestRunSetupRunner.TestingPlatform, null);
        // Only Microsoft.Testing.Platform projects run under such a global.json, unless the project says it is not one.
        if (globalJsonAsks && !IsOff("IsTestingPlatformApplication")) return (TestRunSetupRunner.TestingPlatform, null);
        return (TestRunSetupRunner.VSTest, null);
    }

    /// <summary>The frameworks of a project as its TargetFrameworks or TargetFramework property lists them.</summary>
    public static IReadOnlyList<string> FrameworksOf(IReadOnlyDictionary<string, string> properties)
    {
        var list = properties.GetValueOrDefault("TargetFrameworks") is { Length: > 0 } many ? many : properties.GetValueOrDefault("TargetFramework") ?? "";
        return list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Reads what <c>dotnet msbuild -getProperty:… -getItem:PackageReference</c> prints: the properties, and the names of the packages.</summary>
    internal static (Dictionary<string, string> Properties, IReadOnlyList<string> Packages) ReadEvaluation(string output)
    {
        int start = output.IndexOf('{');
        if (start < 0) throw new InvalidOperationException("MSBuild did not say how the test project is built.");
        using var json = JsonDocument.Parse(output[start..]);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (json.RootElement.TryGetProperty("Properties", out var values) && values.ValueKind == JsonValueKind.Object)
            foreach (var property in values.EnumerateObject()) properties[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.ToString();
        var packages = new List<string>();
        if (json.RootElement.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Object && items.TryGetProperty("PackageReference", out var references) && references.ValueKind == JsonValueKind.Array)
            foreach (var reference in references.EnumerateArray())
                if (reference.ValueKind == JsonValueKind.Object && reference.TryGetProperty("Identity", out var identity) && identity.GetString() is { Length: > 0 } name) packages.Add(name);
        return (properties, packages);
    }

    /// <summary>The global.json the SDK reads for a project: the nearest one in its folder or a folder above it. Null when there is none.</summary>
    public static string? FindGlobalJson(string projectPath)
    {
        for (var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectPath)); !string.IsNullOrEmpty(directory); directory = System.IO.Path.GetDirectoryName(directory))
        {
            var candidate = System.IO.Path.Combine(directory, "global.json");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>The project file and the MSBuild files above it that every project imports by name, which is where test platforms are switched on.</summary>
    internal static IEnumerable<string> ImportedFiles(string projectPath)
    {
        yield return projectPath;
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
        {
            for (var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectPath)); !string.IsNullOrEmpty(directory); directory = System.IO.Path.GetDirectoryName(directory))
            {
                var candidate = System.IO.Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    yield return candidate;
                    break;
                }
            }
        }
    }
}
