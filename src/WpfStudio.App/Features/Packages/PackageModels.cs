using System.Diagnostics;
using System.IO;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

public sealed record PackageSource(string Name, string Address)
{
    public override string ToString() => Name;
}

/// <param name="BroughtInBy">For a transitive package (read-only in the list): the project's own references that bring it in.</param>
/// <param name="Deprecation">Why the package source deprecates it and what to use instead, once checked.</param>
public sealed record InstalledPackage(string Id, string RequestedVersion, string ResolvedVersion, string Frameworks, string? BroughtInBy = null, string? Deprecation = null)
{
    public bool IsTransitive => BroughtInBy is not null;
    public string Detail => BroughtInBy is null ? Frameworks : BroughtInBy.Length == 0 ? $"Transitive · {Frameworks}" : $"Transitive, brought in by {BroughtInBy} · {Frameworks}";
}
public sealed record PackageSearchItem(string Id, string Version, string Description, string Authors, long Downloads,
    string? ProjectUrl, IReadOnlyList<string> Versions, string? SourcesText = null)
{
    /// <summary>Under All sources: the sources that have the package, such as "From nuget.org, company". Empty for a single source.</summary>
    public string SourcesLabel => SourcesText ?? "";
    public string DownloadLabel => Downloads == 0 ? "" : $"{Downloads:N0} downloads";
}
public sealed record PackageInventory(IReadOnlyList<InstalledPackage> Packages, IReadOnlyList<PackageSource> Sources,
    IReadOnlyList<string> ConfigurationFiles, string? CentralVersionsFile, string? Warning);
/// <param name="Output">Standard output only, the one stream a command's JSON can be read from.</param>
/// <param name="Error">Standard error, where the SDK writes warnings that can themselves contain braces.</param>
public sealed record PackageProcessResult(int ExitCode, string Output, string Error = "")
{
    public string Display => Output + Error;
}

public interface IPackageProcessRunner
{
    Task<PackageProcessResult> RunAsync(string directory, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken);
}

public interface INuGetPackageService
{
    Task<PackageInventory> ReadProjectAsync(string projectPath, CancellationToken cancellationToken);
    Task<IReadOnlyList<PackageSearchItem>> SearchAsync(PackageSource source, string query, bool prerelease, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> GetVersionsAsync(PackageSource source, string packageId, bool prerelease, CancellationToken cancellationToken);

    Task<PackageProcessResult> ChangeAsync(string projectPath, string packageId, string? version, bool remove,
        IProgress<string>? output, CancellationToken cancellationToken);

    // Solution-wide checks and edits. The defaults keep other implementations (test doubles) compiling; NuGetPackageService implements them.

    /// <summary>Runs <c>dotnet list package</c> for a solution or project; throws <see cref="PackageListException"/> with a readable reason when it gives no report.</summary>
    Task<PackageListReport> ListAsync(PackageListRequest request, CancellationToken cancellationToken) => throw new NotSupportedException("Package lists are not available here.");
    /// <summary>The enabled package sources as the SDK in <paramref name="directory"/> evaluates NuGet.Config.</summary>
    Task<IReadOnlyList<PackageSource>> ReadSourcesAsync(string directory, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PackageSource>>([]);
    /// <summary>Restores a solution or project once after package files were edited.</summary>
    Task<PackageProcessResult> RestoreAsync(string targetPath, IProgress<string>? output, CancellationToken cancellationToken) => Task.FromResult(new PackageProcessResult(0, ""));
    Task<PackageSettings> LoadSettingsAsync() => Task.FromResult(new PackageSettings());
    Task SaveSettingsAsync(PackageSettings settings) => Task.CompletedTask;

    // Any source, and the sources themselves. The defaults keep test doubles compiling; NuGetPackageService implements them (NuGetPackageService.Feeds.cs).

    /// <summary>
    /// Searches one source: NuGet's V3 search over HTTP where that works, else <c>dotnet package search</c> run in <paramref name="directory"/>
    /// so its nuget.config chain and credentials apply. A source's own failure comes back as the answer's problem; only cancellation throws.
    /// </summary>
    async Task<PackageFeedAnswer> SearchFeedAsync(PackageSource source, string directory, string query, bool prerelease, CancellationToken cancellationToken) =>
        new(await SearchAsync(source, query, prerelease, cancellationToken).ConfigureAwait(false), null);

    /// <summary>Every version of a package on one source, the way <see cref="SearchFeedAsync"/> reaches it.</summary>
    Task<IReadOnlyList<string>> GetFeedVersionsAsync(PackageSource source, string directory, string packageId, bool prerelease, CancellationToken cancellationToken) =>
        GetVersionsAsync(source, packageId, prerelease, cancellationToken);

    /// <summary>Every configured source, enabled or not, with the file it comes from, the source mapping and the files a new source can be saved to.</summary>
    Task<PackageFeedSourceList> ListFeedSourcesAsync(string directory, string? solutionDirectory, CancellationToken cancellationToken) => Task.FromResult(PackageFeedSourceList.Empty);
    /// <summary>The nuget.config chain of a folder (source mapping included), read without running anything.</summary>
    Task<PackageFeedConfigChain> ReadFeedConfigAsync(string directory, CancellationToken cancellationToken) => Task.FromResult(PackageFeedConfigChain.Empty);

    /// <summary>
    /// Adds, enables, disables or removes a source with <c>dotnet nuget … source</c>. <paramref name="password"/> goes to that command and
    /// nowhere else: the command line reported to <paramref name="output"/> shows ***, and output that repeats it is scrubbed.
    /// </summary>
    Task<PackageProcessResult> ChangeFeedSourceAsync(string directory, PackageFeedChange change, string? password, IProgress<string>? output, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Package sources cannot be changed here.");
}

/// <summary>Which listing of <c>dotnet list package</c> to run.</summary>
public enum PackageListKind { Installed, Outdated, Vulnerable, Deprecated }

/// <summary>How far an update may go: <c>--highest-minor</c> keeps the major version, <c>--highest-patch</c> the minor too.</summary>
public enum PackageUpdateRange { Latest, Minor, Patch }

/// <param name="TargetPath">A solution (.sln, .slnx, .slnf) or project file.</param>
public sealed record PackageListRequest(string TargetPath, PackageListKind Kind, bool IncludeTransitive = false, bool IncludePrerelease = false, PackageUpdateRange Range = PackageUpdateRange.Latest);

/// <summary>Uses ArgumentList rather than a shell, and always respects the opened project's SDK selection.</summary>
public sealed class PackageProcessRunner : IPackageProcessRunner
{
    public static ProcessStartInfo CreateStartInfo(string directory, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildExtensionsPath32",
                     "MSBuildExtensionsPath64", "MSBuildToolsPath", "MSBuildBinPath", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR",
                     "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR" }) start.Environment.Remove(name);
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    public async Task<PackageProcessResult> RunAsync(string directory, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(CreateStartInfo(directory, arguments)) ?? throw new IOException("Unable to start dotnet. Install the SDK selected by global.json.");
        var standardOutput = new System.Text.StringBuilder();
        var standardError = new System.Text.StringBuilder();
        async Task PumpAsync(StreamReader reader, System.Text.StringBuilder captured)
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (captured.Length < 2 * 1024 * 1024) captured.AppendLine(line.Length > 32768 ? line[..32768] : line);
                output?.Report(line.Length > 32768 ? line[..32768] : line);
            }
        }
        using var registration = cancellationToken.Register(() => Kill(process));
        var readers = Task.WhenAll(PumpAsync(process.StandardOutput, standardOutput), PumpAsync(process.StandardError, standardError));
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await readers.ConfigureAwait(false);
            return new(process.ExitCode, standardOutput.ToString(), standardError.ToString());
        }
        catch
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                await readers.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            throw;
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
