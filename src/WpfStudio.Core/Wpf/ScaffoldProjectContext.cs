using System.Diagnostics;
using System.Text.Json;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Wpf;

/// <summary>Evaluated build conventions, including imported props and central package versions.</summary>
public sealed record ScaffoldProjectContext(string RootNamespace, bool HasToolkit, bool ManageVersionsCentrally, bool SupportsPartialProperties, bool DefaultCompileItems, bool DefaultPageItems, bool EvaluationSucceeded)
{
    /// <summary>Evaluation normally takes seconds, and scaffolding can go on without it, so a wedged MSBuild must not hold it up.</summary>
    private static readonly TimeSpan EvaluationTimeout = TimeSpan.FromMinutes(1);
    /// <summary>The evaluated LangVersion, such as 12.0; empty where the project leaves it to its compiler.</summary>
    public string LanguageVersion { get; init; } = "";
    /// <summary>The evaluated target framework, or the first of several. With <see cref="LanguageVersion"/> it decides what a new C# file may use.</summary>
    public string TargetFramework { get; init; } = "";
    /// <summary>Whether the project references Microsoft.Xaml.Behaviors.Wpf, which a new behavior derives from.</summary>
    public bool HasBehaviors { get; init; }
    /// <summary>Whether the evaluated Nullable property enables annotations, so a new C# file may write <c>string?</c>.</summary>
    public bool NullableEnabled { get; init; }

    public static async Task<ScaffoldProjectContext?> TryEvaluateAsync(string projectPath, CancellationToken token, TimeSpan? timeout = null)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(projectPath)!, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildExtensionsPath32", "MSBuildExtensionsPath64", "MSBuildToolsPath", "MSBuildBinPath", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR" }) start.Environment.Remove(name);
        foreach (var arg in new[] { "msbuild", projectPath, "-nologo", "-getProperty:RootNamespace,LangVersion,TargetFramework,TargetFrameworks,ManagePackageVersionsCentrally,EnableDefaultCompileItems,EnableDefaultPageItems,EnableDefaultItems,Nullable", "-getItem:PackageReference,PackageVersion" }) start.ArgumentList.Add(arg);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout ?? EvaluationTimeout);
        try
        {
            using var process = Process.Start(start)!;
            using var cancellation = new ProcessCancellation(process, deadline.Token);
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var error = process.StandardError.ReadToEndAsync(deadline.Token);
            string text;
            try
            {
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                text = await output.ConfigureAwait(false);
                await error.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // It runs in the project's folder, which the caller may be about to change.
                await cancellation.EndAsync().ConfigureAwait(false);
                output.Forget();
                error.Forget();
                throw;
            }
            var begin = text.IndexOf('{');
            if (process.ExitCode != 0 || begin < 0) return null;
            using var json = JsonDocument.Parse(text[begin..]);
            var properties = json.RootElement.GetProperty("Properties");
            string Property(string key) => properties.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
            var items = json.RootElement.GetProperty("Items");
            var references = items.GetProperty("PackageReference").EnumerateArray().Where(e => e.GetProperty("Identity").GetString()?.Equals("CommunityToolkit.Mvvm", StringComparison.OrdinalIgnoreCase) == true).ToArray();
            var versions = items.GetProperty("PackageVersion").EnumerateArray().Where(e => e.GetProperty("Identity").GetString()?.Equals("CommunityToolkit.Mvvm", StringComparison.OrdinalIgnoreCase) == true).ToArray();
            var versionText = references.Concat(versions).Select(e => e.TryGetProperty("Version", out var value) ? value.GetString() : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            var toolkitSupportsPartial = references.Length == 0 || Version.TryParse(versionText?.Split('-')[0], out var version) && version >= new Version(8, 4);
            var language = Property("LangVersion");
            // MSBuild resolves normal default language versions to a number. Unknown/latest/preview use the safe classic form.
            var compilerSupportsPartialInitializer = int.TryParse(language.Split('.')[0], out var major) && major >= 14;
            var defaults = !Property("EnableDefaultItems").Equals("false", StringComparison.OrdinalIgnoreCase);
            return new ScaffoldProjectContext(Property("RootNamespace"), references.Length > 0, Property("ManagePackageVersionsCentrally").Equals("true", StringComparison.OrdinalIgnoreCase),
                toolkitSupportsPartial && compilerSupportsPartialInitializer, defaults && !Property("EnableDefaultCompileItems").Equals("false", StringComparison.OrdinalIgnoreCase),
                defaults && !Property("EnableDefaultPageItems").Equals("false", StringComparison.OrdinalIgnoreCase), true)
            {
                LanguageVersion = language,
                HasBehaviors = items.GetProperty("PackageReference").EnumerateArray().Any(e => e.GetProperty("Identity").GetString()?.Equals(ScaffoldingService.BehaviorsPackage, StringComparison.OrdinalIgnoreCase) == true),
                NullableEnabled = Property("Nullable") is var nullable && (nullable.Equals("enable", StringComparison.OrdinalIgnoreCase) || nullable.Equals("annotations", StringComparison.OrdinalIgnoreCase)),
                TargetFramework = Property("TargetFramework") is { Length: > 0 } single ? single : Property("TargetFrameworks").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? ""
            };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; } // Out of time: the same as an evaluation that failed.
        catch (Exception exception) when (exception is not OperationCanceledException) { return null; }
    }
}
